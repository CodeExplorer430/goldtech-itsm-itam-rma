using Goldtech.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Identity;

/// <summary>
/// Operator-only CLI commands (--account-op) executed with database-owner credentials for privileged
/// AccountAdmin / IsProtected lifecycle management and emergency last-administrator recovery.
/// </summary>
public static class OperatorAccountCommands
{
    public static async Task ExecuteAsync(
        Database db,
        UserManager<User> users,
        RoleManager<IdentityRole<Guid>> roles,
        TimeProvider clock,
        string action,
        string username,
        string? newPassword = null,
        bool? protectedFlag = null,
        bool allowLastAdmin = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username)) throw new InvalidOperationException("Target username is required");
        if (string.IsNullOrWhiteSpace(action)) throw new InvalidOperationException("Operator action is required");

        var now = clock.GetUtcNow();
        var normalized = users.NormalizeName(username.Trim());
        var targetId = await db.Users.AsNoTracking()
            .Where(u => u.NormalizedUserName == normalized)
            .Select(u => (Guid?)u.Id)
            .SingleOrDefaultAsync(ct) ?? throw new InvalidOperationException("Target account not found");

        var accountAdminRole = await db.Roles.AsNoTracking()
            .SingleOrDefaultAsync(r => r.NormalizedName == "ACCOUNTADMIN", ct);
        if (accountAdminRole is null)
        {
            var created = await roles.CreateAsync(new IdentityRole<Guid>(AccountRoles.AccountAdminRole));
            if (!created.Succeeded) throw new InvalidOperationException("Failed to initialize AccountAdmin role");
            accountAdminRole = await db.Roles.AsNoTracking().SingleAsync(r => r.NormalizedName == "ACCOUNTADMIN", ct);
        }

        db.ChangeTracker.Clear();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Canonical lock order: AspNetUsers -> AccountCredentials -> AspNetUserRoles -> Sessions -> SecurityEvents.
        var target = await AccountLifecycleService.LockUserForUpdateAsync(db, targetId, ct)
            ?? throw new InvalidOperationException("Target account not found");
        var hasAccountAdmin = await db.UserRoles.AsNoTracking()
            .AnyAsync(ur => ur.UserId == target.Id && ur.RoleId == accountAdminRole.Id, ct);

        string auditAction;
        string? auditDetail = null;
        var revokeSessionsAndCredentials = false;

        switch (action.Trim().ToLowerInvariant())
        {
            case "promote-account-admin":
                target.IsProtected = true;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                revokeSessionsAndCredentials = true;
                if (!hasAccountAdmin)
                    db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = target.Id, RoleId = accountAdminRole.Id });
                auditAction = "operator_promoted_account_admin";
                auditDetail = "protected=true";
                break;

            case "demote-account-admin":
                if (hasAccountAdmin && !allowLastAdmin)
                    await EnsureAnotherActiveAccountAdminExistsAsync(db, accountAdminRole.Id, target.Id, now, ct);
                // Canonical lock order: AccountCredentials before AspNetUserRoles before Sessions.
                await db.AccountCredentials
                    .Where(c => c.TargetUserId == target.Id && c.ConsumedAt == null && c.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);
                if (hasAccountAdmin)
                    await db.UserRoles.Where(ur => ur.UserId == target.Id && ur.RoleId == accountAdminRole.Id).ExecuteDeleteAsync(ct);
                if (protectedFlag.HasValue) target.IsProtected = protectedFlag.Value;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                revokeSessionsAndCredentials = true;
                auditAction = "operator_demoted_account_admin";
                auditDetail = $"protected={target.IsProtected.ToString().ToLowerInvariant()}";
                break;

            case "set-protected":
                if (!protectedFlag.HasValue) throw new InvalidOperationException("GOLDTECH_PILOT_PROTECTED=true|false is required");
                if (!protectedFlag.Value && hasAccountAdmin)
                    throw new InvalidOperationException("Cannot unprotect an account while it holds AccountAdmin");
                target.IsProtected = protectedFlag.Value;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                revokeSessionsAndCredentials = true;
                auditAction = "operator_protected_updated";
                auditDetail = $"protected={target.IsProtected.ToString().ToLowerInvariant()}";
                break;

            case "reset-password":
                if (string.IsNullOrEmpty(newPassword)) throw new InvalidOperationException("New operator password is required");
                var policyError = PasswordPolicy.Validate(newPassword, target.UserName);
                if (policyError is not null) throw new InvalidOperationException($"Password rejected: {policyError}");
                target.PasswordHash = users.PasswordHasher.HashPassword(target, newPassword);
                target.PendingActivation = false;
                target.LockoutEnd = null;
                target.AccessFailedCount = 0;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                revokeSessionsAndCredentials = true;
                auditAction = "operator_reset_password";
                break;

            case "disable":
                if (hasAccountAdmin && !allowLastAdmin)
                    await EnsureAnotherActiveAccountAdminExistsAsync(db, accountAdminRole.Id, target.Id, now, ct);
                target.Enabled = false;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                revokeSessionsAndCredentials = true;
                auditAction = "operator_disabled_account";
                break;

            case "enable":
                target.Enabled = true;
                target.LockoutEnd = null;
                target.AccessFailedCount = 0;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                revokeSessionsAndCredentials = true;
                auditAction = "operator_enabled_account";
                break;

            case "unlock":
                target.LockoutEnd = null;
                target.AccessFailedCount = 0;
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                auditAction = "operator_unlocked_account";
                break;

            default:
                throw new InvalidOperationException($"Unsupported operator action: {action}");
        }

        if (revokeSessionsAndCredentials)
            await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, target.Id, now, revokeCredentials: true, ct);

        db.SecurityEvents.Add(new SecurityEvent
        {
            ActorId = target.Id,
            TargetUserId = target.Id,
            Action = auditAction,
            Result = "succeeded",
            Detail = auditDetail,
            At = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task EnsureAnotherActiveAccountAdminExistsAsync(
        Database db, Guid accountAdminRoleId, Guid excludingUserId, DateTimeOffset now, CancellationToken ct)
    {
        var others = await db.UserRoles.AsNoTracking()
            .CountAsync(ur =>
                ur.RoleId == accountAdminRoleId &&
                ur.UserId != excludingUserId &&
                db.Users.Any(u => u.Id == ur.UserId && u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now)), ct);
        if (others == 0)
            throw new InvalidOperationException("Cannot disable or demote the last active AccountAdmin without --allow-last-admin");
    }
}
