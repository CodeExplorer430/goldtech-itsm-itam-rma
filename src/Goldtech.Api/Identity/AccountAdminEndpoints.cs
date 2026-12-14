using System.Security.Claims;
using Goldtech.Api.Assets;
using Goldtech.Api.Data;
using Goldtech.Api.ProductService;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Goldtech.Api.Identity;

public static class AccountAdminEndpoints
{
    private static readonly string[] AllowedVerificationChannels = ["WalkIn", "Phone", "VoIP", "Viber", "Other"];

    internal static IResult Problem(int status, string code, string title) =>
        Results.Problem(statusCode: status, title: title, extensions: new Dictionary<string, object?> { ["code"] = code });

    internal static Guid ActorId(HttpContext c) => Guid.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static Guid SessionId(HttpContext c) => Guid.Parse(c.User.FindFirstValue("session")!);

    internal static async Task<IResult?> TrySaveAndCommitAsync(Database db, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Problem(412, "concurrency_conflict", "Account was updated concurrently; refresh and retry");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Problem(409, "username_exists", "An account with this username already exists");
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected)
        {
            return Problem(412, "concurrency_conflict", "Account was updated concurrently; refresh and retry");
        }
    }

    internal static bool TryParseIfMatch(HttpContext c, out long version)
    {
        version = 0;
        var raw = c.Request.Headers.IfMatch.ToString().Trim();
        if (raw.Length < 3 || raw[0] != '"' || raw[^1] != '"') return false;
        return long.TryParse(raw[1..^1], out version) && version >= 1;
    }

    internal static async Task<IResult?> RequireAdminReadAsync(HttpContext c, Database db, TimeProvider clock) =>
        await VerifyActorAsync(c, db, clock.GetUtcNow(), requireReauth: false);

    internal static async Task<IResult?> VerifyActorAsync(HttpContext c, Database db, DateTimeOffset now, bool requireReauth)
    {
        if (!c.User.IsInRole(AccountRoles.AccountAdminRole))
            return Problem(403, "account_admin_required", "Account administration permission required");

        var actorId = ActorId(c);
        var sessionId = SessionId(c);
        var actor = await db.Users.AsNoTracking()
            .Where(u => u.Id == actorId)
            .Select(u => new { u.Enabled, u.PendingActivation, u.AccessExpiresAt, u.SecurityStamp })
            .SingleOrDefaultAsync(c.RequestAborted);
        if (actor is null || !actor.Enabled || actor.PendingActivation || (actor.AccessExpiresAt is not null && actor.AccessExpiresAt <= now))
            return Results.Unauthorized();

        var session = await db.Sessions.AsNoTracking()
            .Where(s => s.Id == sessionId && s.UserId == actorId && s.ExpiresAt > now)
            .Select(s => new { s.SecurityStamp, s.ReauthenticatedAt })
            .SingleOrDefaultAsync(c.RequestAborted);
        if (session is null || !string.Equals(session.SecurityStamp, actor.SecurityStamp, StringComparison.Ordinal))
            return Results.Unauthorized();

        var hasAdminRole = await db.UserRoles.AsNoTracking()
            .AnyAsync(ur => ur.UserId == actorId && db.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == "ACCOUNTADMIN"), c.RequestAborted);
        if (!hasAdminRole)
            return Problem(403, "account_admin_required", "Account administration permission required");

        if (requireReauth && (session.ReauthenticatedAt is null || now - session.ReauthenticatedAt.Value > AccountRoles.ReauthWindow))
            return Problem(403, "reauthentication_required", "Recent password confirmation is required for this administrative action");

        return null;
    }

    internal static string? ValidateOptionalText(string? value, int maxLength, out string? cleaned)
    {
        cleaned = null;
        if (value is null) return null;
        if (InputText.HasNul(value)) return "invalid_input";
        var trimmed = value.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length > maxLength) return "invalid_input";
        cleaned = trimmed;
        return null;
    }

    internal static string? ValidateVerificationChannel(string? channel, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(channel)) return null;
        if (InputText.HasNul(channel)) return "invalid_verification_channel";
        var match = AllowedVerificationChannels.FirstOrDefault(v => v.Equals(channel.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null) return "invalid_verification_channel";
        normalized = match;
        return null;
    }

    internal static async Task<string[]> LoadRolesAsync(Database db, Guid userId, CancellationToken ct) =>
        await (from ur in db.UserRoles.AsNoTracking()
               join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
               where ur.UserId == userId && r.Name != null
               orderby r.Name
               select r.Name!).ToArrayAsync(ct);

    internal static AccountSummary ToSummary(User u, string[] roles, DateTimeOffset now) =>
        new(u.Id, u.UserName ?? "", u.DisplayName, u.Department, u.SupportedOrganization, u.Site,
            u.AccessCategory, u.AccessExpiresAt, u.Enabled, u.PendingActivation,
            u.LockoutEnd is not null && u.LockoutEnd > now, u.IsProtected, u.AccountVersion, roles);

    /// <summary>
    /// Acquires canonical AspNetUsers FOR UPDATE lock on targetId inside an active transaction, then
    /// re-verifies actor authorization/reauth, target protection, and If-Match AccountVersion.
    /// </summary>
    internal static async Task<(User? Target, string[] Roles, IResult? Error)> LockManageableTargetInTransactionAsync(
        HttpContext c, Database db, DateTimeOffset now, Guid targetId, long expectedVersion, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx)
    {
        // Step 1: Lock target AspNetUsers row FIRST (canonical lock order).
        var target = await AccountLifecycleService.LockUserForUpdateAsync(db, targetId, c.RequestAborted);
        if (await VerifyActorAsync(c, db, now, requireReauth: true) is { } actorErr)
            return (null, [], actorErr);
        if (target is null)
            return (null, [], Problem(404, "account_not_found", "Account not found"));

        var roles = await LoadRolesAsync(db, target.Id, c.RequestAborted);
        if (target.Id == ActorId(c) || target.IsProtected || roles.Contains(AccountRoles.AccountAdminRole, StringComparer.Ordinal))
        {
            db.SecurityEvents.Add(new SecurityEvent
            {
                ActorId = ActorId(c), TargetUserId = target.Id, Action = "protected_account_denied", Result = "denied", At = now
            });
            await db.SaveChangesAsync(c.RequestAborted);
            await tx.CommitAsync(c.RequestAborted);
            return (null, [], Problem(403, "protected_account", "Protected and AccountAdmin accounts are managed through the operator channel"));
        }
        if (target.AccountVersion != expectedVersion)
            return (null, [], Problem(412, "concurrency_conflict", "Account was modified concurrently; refresh and retry"));
        return (target, roles, null);
    }

    internal static async Task<AccountResponsibilities> ComputeResponsibilitiesAsync(Database db, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var activeTickets = await db.Tickets.AsNoTracking()
            .CountAsync(t => t.TechnicianId == userId && (t.Status == "Assigned" || t.Status == "InProgress"), ct);
        var pendingTickets = await db.Tickets.AsNoTracking()
            .CountAsync(t => t.TechnicianId == userId && t.Status == "InProgress" && t.PendingReason != null, ct);
        var assignedAssets = await db.Set<InternalAsset>().AsNoTracking()
            .CountAsync(a => a.TechnicianId == userId, ct);
        var custodyAssets = await db.Set<InternalAsset>().AsNoTracking()
            .CountAsync(a => a.CustodianId == userId, ct);
        var assignedRma = await db.Set<ProductServiceCase>().AsNoTracking()
            .CountAsync(r => r.TechnicianId == userId && (r.Status == "Assigned" || r.Status == "Assessing"), ct);
        var activeSessions = await db.Sessions.AsNoTracking()
            .CountAsync(s => s.UserId == userId && s.ExpiresAt > now, ct);
        return new(activeTickets, pendingTickets, assignedAssets, custodyAssets, assignedRma, activeSessions);
    }

    public static void MapAccountAdminEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/v1/accounts").WithTags("AccountAdmin").RequireAuthorization();

        g.MapGet("", async (HttpContext c, Database db, TimeProvider clock, string? q, string? status, string? role, string? accessCategory, int? limit, string? cursor) =>
        {
            if (await RequireAdminReadAsync(c, db, clock) is { } err) return err;
            var size = limit ?? 25;
            if (size is < 1 or > 50) return Problem(400, "invalid_page", "Invalid page size");
            if (q is { Length: > 120 } || InputText.HasAnyNul(q, status, role, accessCategory, cursor))
                return Problem(400, "invalid_query", "Invalid search filter");
            var now = clock.GetUtcNow();
            var query = db.Users.AsNoTracking().Where(u => u.UserName != null);

            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                var pattern = $"%{term}%";
                query = query.Where(u =>
                    EF.Functions.ILike(u.UserName!, pattern, "\\") ||
                    (u.DisplayName != null && EF.Functions.ILike(u.DisplayName, pattern, "\\")) ||
                    (u.Department != null && EF.Functions.ILike(u.Department, pattern, "\\")));
            }
            if (!string.IsNullOrWhiteSpace(status))
            {
                query = status.Trim().ToLowerInvariant() switch
                {
                    "active" => query.Where(u => u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now)),
                    "disabled" => query.Where(u => !u.Enabled),
                    "pending" => query.Where(u => u.Enabled && u.PendingActivation),
                    "expired" => query.Where(u => u.Enabled && u.AccessExpiresAt != null && u.AccessExpiresAt <= now),
                    "locked" => query.Where(u => u.LockoutEnd != null && u.LockoutEnd > now),
                    _ => query.Where(_ => false)
                };
            }
            if (!string.IsNullOrWhiteSpace(role))
            {
                var rName = role.Trim();
                query = query.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == rName)));
            }
            if (!string.IsNullOrWhiteSpace(accessCategory))
            {
                var cat = accessCategory.Trim();
                query = query.Where(u => u.AccessCategory == cat);
            }
            if (!string.IsNullOrWhiteSpace(cursor))
            {
                var parts = cursor.Split('|', 2);
                if (parts.Length != 2 || !Guid.TryParse(parts[1], out var cid))
                    return Problem(400, "invalid_cursor", "Invalid pagination cursor");
                var cUser = parts[0];
                query = query.Where(u => string.Compare(u.UserName!, cUser) > 0 || (u.UserName == cUser && u.Id.CompareTo(cid) > 0));
            }

            var usersPage = await query.OrderBy(u => u.UserName).ThenBy(u => u.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            var hasMore = usersPage.Count > size;
            if (hasMore) usersPage.RemoveAt(usersPage.Count - 1);
            var ids = usersPage.Select(u => u.Id).ToArray();
            var roleRows = await (from ur in db.UserRoles.AsNoTracking()
                                  join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
                                  where ids.Contains(ur.UserId) && r.Name != null
                                  select new { ur.UserId, Name = r.Name! }).ToListAsync(c.RequestAborted);
            var roleMap = roleRows.GroupBy(x => x.UserId).ToDictionary(grp => grp.Key, grp => grp.Select(x => x.Name).OrderBy(n => n).ToArray());
            var items = usersPage.Select(u => ToSummary(u, roleMap.TryGetValue(u.Id, out var r) ? r : [], now)).ToList();
            var nextCursor = hasMore ? $"{usersPage[^1].UserName}|{usersPage[^1].Id:D}" : null;
            return Results.Ok(new AccountPage(items, nextCursor));
        });

        g.MapGet("/{id:guid}", async (Guid id, HttpContext c, Database db, TimeProvider clock) =>
        {
            if (await RequireAdminReadAsync(c, db, clock) is { } err) return err;
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, c.RequestAborted);
            if (user is null) return Problem(404, "account_not_found", "Account not found");
            var roles = await LoadRolesAsync(db, user.Id, c.RequestAborted);
            c.Response.Headers.ETag = $"\"{user.AccountVersion}\"";
            return Results.Ok(ToSummary(user, roles, clock.GetUtcNow()));
        });

        g.MapGet("/{id:guid}/responsibilities", async (Guid id, HttpContext c, Database db, TimeProvider clock) =>
        {
            if (await RequireAdminReadAsync(c, db, clock) is { } err) return err;
            if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == id, c.RequestAborted))
                return Problem(404, "account_not_found", "Account not found");
            return Results.Ok(await ComputeResponsibilitiesAsync(db, id, clock.GetUtcNow(), c.RequestAborted));
        });

        g.MapGet("/{id:guid}/security-events", async (Guid id, HttpContext c, Database db, TimeProvider clock) =>
        {
            if (await RequireAdminReadAsync(c, db, clock) is { } err) return err;
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, c.RequestAborted);
            if (user is null) return Problem(404, "account_not_found", "Account not found");
            var roles = await LoadRolesAsync(db, user.Id, c.RequestAborted);
            if ((user.IsProtected || roles.Contains(AccountRoles.AccountAdminRole, StringComparer.Ordinal)) && user.Id != ActorId(c))
                return Problem(403, "protected_account", "Security history for protected accounts is restricted");
            var items = await db.SecurityEvents.AsNoTracking()
                .Where(e => e.TargetUserId == id || (e.TargetUserId == null && e.ActorId == id))
                .OrderByDescending(e => e.Id)
                .Take(100)
                .Select(e => new SecurityEventItem(e.Id, e.ActorId, e.TargetUserId, e.Action, e.Result, e.Detail, e.At))
                .ToListAsync(c.RequestAborted);
            return Results.Ok(new { items });
        });

        g.MapPost("", async (CreateAccountRequest input, HttpContext c, Database db, UserManager<User> users, IConfiguration config, TimeProvider clock) =>
        {
            var now = clock.GetUtcNow();
            if (!AccountRoles.IsValidUsername(input.Username))
                return Problem(400, "invalid_username", "Username must be 3-100 characters using letters, numbers, '.', '-', '_', or '@'");
            if (ValidateOptionalText(input.DisplayName, 120, out var displayName) is not null ||
                ValidateOptionalText(input.Department, 120, out var department) is not null ||
                ValidateOptionalText(input.SupportedOrganization, 120, out var supportedOrg) is not null ||
                ValidateOptionalText(input.Site, 120, out var site) is not null)
                return Problem(400, "invalid_profile", "Invalid account profile field");

            var category = string.IsNullOrWhiteSpace(input.AccessCategory) ? "Employee" : input.AccessCategory.Trim();
            if (!AccountRoles.IsValidAccessCategory(category))
                return Problem(400, "invalid_access_category", "Unsupported access category");
            if (input.AccessExpiresAt is not null && input.AccessExpiresAt <= now)
                return Problem(400, "invalid_access_expiry", "Access expiry must be in the future");

            var requestedRoles = (input.Roles is { Length: > 0 } ? input.Roles : ["Requester"])
                .Select(r => r?.Trim() ?? "").Distinct(StringComparer.Ordinal).ToArray();
            if (requestedRoles.Length == 0 || requestedRoles.Any(r => !AccountRoles.IsKnownRole(r)))
                return Problem(400, "invalid_role", "One or more roles are invalid");
            if (requestedRoles.Any(r => !AccountRoles.IsOrdinaryRole(r)))
                return Problem(403, "forbidden_role", "AccountAdmin role cannot be assigned through HTTP administration");

            var normalizedUsername = users.NormalizeName(input.Username.Trim());
            var actor = ActorId(c);
            var user = new User
            {
                Id = Guid.NewGuid(),
                UserName = input.Username.Trim(),
                NormalizedUserName = normalizedUsername,
                DisplayName = displayName,
                Department = department,
                SupportedOrganization = supportedOrg,
                Site = site,
                AccessCategory = category,
                AccessExpiresAt = input.AccessExpiresAt,
                Enabled = true,
                PendingActivation = true,
                IsProtected = false,
                AccountVersion = 1,
                LockoutEnabled = true,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                ConcurrencyStamp = Guid.NewGuid().ToString()
            };

            IssuedCredential issued;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                if (await VerifyActorAsync(c, db, now, requireReauth: true) is { } actorErr) return actorErr;
                if (await db.Users.AsNoTracking().AnyAsync(u => u.NormalizedUserName == normalizedUsername, c.RequestAborted))
                    return Problem(409, "username_exists", "An account with this username already exists");

                var roleIds = await db.Roles.AsNoTracking()
                    .Where(r => r.Name != null && requestedRoles.Contains(r.Name))
                    .Select(r => new { r.Id, Name = r.Name! })
                    .ToListAsync(c.RequestAborted);
                if (roleIds.Count != requestedRoles.Length)
                    return Problem(400, "role_catalog_missing", "Required role catalog entries are missing");

                db.Users.Add(user);
                foreach (var r in roleIds)
                    db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = r.Id });
                issued = await AccountLifecycleService.IssueCredentialAsync(
                    db, user, actor, AccountRoles.PurposeActivation, AccountLifecycleService.ReadActivationTtl(config), now, c.RequestAborted);
                db.SecurityEvents.Add(new SecurityEvent
                {
                    ActorId = actor, TargetUserId = user.Id, Action = "account_created", Result = "succeeded",
                    Detail = $"roles={string.Join(",", requestedRoles.OrderBy(x => x))};category={category}", At = now
                });
                db.SecurityEvents.Add(new SecurityEvent
                {
                    ActorId = actor, TargetUserId = user.Id, Action = "activation_issued", Result = "succeeded", At = now
                });
                if (await TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }

            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers.ETag = $"\"{user.AccountVersion}\"";
            return Results.Created($"/api/v1/accounts/{user.Id}", new CreateAccountResponse(
                ToSummary(user, requestedRoles.OrderBy(x => x).ToArray(), now), issued.PlaintextCode, issued.Record.ExpiresAt));
        });

        g.MapPatch("/{id:guid}", async (Guid id, UpdateAccountRequest input, HttpContext c, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            if (!TryParseIfMatch(c, out var expectedVersion))
                return Problem(412, "precondition_required", "Current If-Match version is required");
            if (ValidateOptionalText(input.DisplayName, 120, out var displayName) is not null ||
                ValidateOptionalText(input.Department, 120, out var department) is not null ||
                ValidateOptionalText(input.SupportedOrganization, 120, out var supportedOrg) is not null ||
                ValidateOptionalText(input.Site, 120, out var site) is not null)
                return Problem(400, "invalid_profile", "Invalid account profile field");

            var now = clock.GetUtcNow();
            User target;
            string[] roles;
            List<string> evicted = [];
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, loadedRoles, targetErr) = await LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;
                roles = loadedRoles;

                var category = input.AccessCategory is null ? target.AccessCategory : input.AccessCategory.Trim();
                if (!AccountRoles.IsValidAccessCategory(category))
                    return Problem(400, "invalid_access_category", "Unsupported access category");

                var wasExpired = target.IsExpiredAt(now);
                if (input.DisplayName is not null) target.DisplayName = displayName;
                if (input.Department is not null) target.Department = department;
                if (input.SupportedOrganization is not null) target.SupportedOrganization = supportedOrg;
                if (input.Site is not null) target.Site = site;
                target.AccessCategory = category;
                if (input.ClearAccessExpiresAt) target.AccessExpiresAt = null;
                else if (input.AccessExpiresAt is not null) target.AccessExpiresAt = input.AccessExpiresAt;
                target.AccountVersion++;
                target.ConcurrencyStamp = Guid.NewGuid().ToString();

                var isNowExpired = target.IsExpiredAt(now);
                if (isNowExpired || wasExpired)
                {
                    target.SecurityStamp = Guid.NewGuid().ToString("N");
                    evicted = await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, target.Id, now, revokeCredentials: isNowExpired, c.RequestAborted);
                }

                db.SecurityEvents.Add(new SecurityEvent
                {
                    ActorId = ActorId(c), TargetUserId = target.Id, Action = "account_updated", Result = "succeeded",
                    Detail = $"category={target.AccessCategory};expires={(target.AccessExpiresAt?.ToString("O") ?? "none")}", At = now
                });
                if (await TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }

            AccountLifecycleService.EvictFromIndex(sessionIndex, evicted);
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.Ok(ToSummary(target, roles, now));
        });

        g.MapPut("/{id:guid}/roles", async (Guid id, UpdateRolesRequest input, HttpContext c, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            if (!TryParseIfMatch(c, out var expectedVersion))
                return Problem(412, "precondition_required", "Current If-Match version is required");
            if (input.Roles is null || input.Roles.Length == 0)
                return Problem(400, "invalid_role", "At least one role is required");
            var desired = input.Roles.Select(r => r?.Trim() ?? "").Distinct(StringComparer.Ordinal).OrderBy(x => x).ToArray();
            if (desired.Any(r => !AccountRoles.IsKnownRole(r)))
                return Problem(400, "invalid_role", "One or more roles are invalid");
            if (desired.Any(r => !AccountRoles.IsOrdinaryRole(r)))
                return Problem(403, "forbidden_role", "AccountAdmin role cannot be assigned through HTTP administration");

            var now = clock.GetUtcNow();
            User target;
            List<string> evicted = [];
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, currentRoles, targetErr) = await LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;

                var roleCatalog = await db.Roles.AsNoTracking()
                    .Where(r => r.Name != null && AccountRoles.OrdinaryRoles.Contains(r.Name))
                    .ToDictionaryAsync(r => r.Name!, r => r.Id, StringComparer.Ordinal, c.RequestAborted);
                var added = desired.Except(currentRoles, StringComparer.Ordinal).ToArray();
                var removed = currentRoles.Except(desired, StringComparer.Ordinal).ToArray();

                target.AccountVersion++;
                target.ConcurrencyStamp = Guid.NewGuid().ToString();

                // Canonical order: AspNetUsers (locked) -> AccountCredentials -> AspNetUserRoles -> Sessions -> SecurityEvents.
                var permissionChanged = added.Length > 0 || removed.Length > 0;
                if (permissionChanged)
                {
                    target.SecurityStamp = Guid.NewGuid().ToString("N");
                    await db.AccountCredentials
                        .Where(ac => ac.TargetUserId == target.Id && ac.ConsumedAt == null && ac.RevokedAt == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(ac => ac.RevokedAt, now), c.RequestAborted);
                }

                foreach (var r in removed)
                {
                    if (roleCatalog.TryGetValue(r, out var rid))
                        await db.UserRoles.Where(ur => ur.UserId == target.Id && ur.RoleId == rid).ExecuteDeleteAsync(c.RequestAborted);
                }
                foreach (var r in added)
                    db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = target.Id, RoleId = roleCatalog[r] });

                if (permissionChanged)
                    evicted = await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, target.Id, now, revokeCredentials: false, c.RequestAborted);

                db.SecurityEvents.Add(new SecurityEvent
                {
                    ActorId = ActorId(c), TargetUserId = target.Id, Action = "roles_updated", Result = "succeeded",
                    Detail = $"roles={string.Join(",", desired)}", At = now
                });
                if (await TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }

            AccountLifecycleService.EvictFromIndex(sessionIndex, evicted);
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.Ok(ToSummary(target, desired, now));
        });

        AccountAdminActions.MapLifecycleActions(g);
    }
}
