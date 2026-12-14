using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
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
    public const string OperatorOriginPrefix = "origin=operator_cli";

    // Narrow transaction advisory lock serializing operator AccountAdmin availability checks
    // so simultaneous disable/demote commands against two different admins cannot leave 0 usable admins.
    internal static readonly long AccountAdminLifecycleLockKey =
        BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes("goldtech/operator/account-admin-lifecycle-v1")));

    // Test-only synchronization hook (null in production) for deterministic concurrent two-admin tests.
    internal static Func<Guid, CancellationToken, Task>? OnAfterAdminLockAcquired { get; set; }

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

        var normalizedAction = action.Trim().ToLowerInvariant();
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

        // Lock hierarchy: optional AccountAdmin advisory lock -> AspNetUsers FOR UPDATE -> AccountCredentials -> AspNetUserRoles -> Sessions -> SecurityEvents.
        if (normalizedAction is "promote-account-admin" or "demote-account-admin" or "disable" or "enable" or "unlock")
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({AccountAdminLifecycleLockKey})", ct);
            if (OnAfterAdminLockAcquired is { } hook) await hook(targetId, ct);
        }

        var target = await AccountLifecycleService.LockUserForUpdateAsync(db, targetId, ct)
            ?? throw new InvalidOperationException("Target account not found");
        var hasAccountAdmin = await db.UserRoles.AsNoTracking()
            .AnyAsync(ur => ur.UserId == target.Id && ur.RoleId == accountAdminRole.Id, ct);

        string auditAction;
        string? auditDetail = null;
        var revokeSessionsAndCredentials = false;

        switch (normalizedAction)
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
                    await EnsureAnotherUsableAccountAdminExistsAsync(db, accountAdminRole.Id, target.Id, now, ct);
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
                    await EnsureAnotherUsableAccountAdminExistsAsync(db, accountAdminRole.Id, target.Id, now, ct);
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

        // Preserve FK without fabricating a synthetic user row; explicitly tag origin=operator_cli to distinguish
        // infrastructure-operator commands from employee self-service actions.
        var detail = string.IsNullOrEmpty(auditDetail) ? OperatorOriginPrefix : $"{OperatorOriginPrefix};{auditDetail}";
        if (detail.Length > 200) detail = detail[..200];
        db.SecurityEvents.Add(new SecurityEvent
        {
            ActorId = target.Id,
            TargetUserId = target.Id,
            Action = auditAction,
            Result = "succeeded",
            Detail = detail,
            At = now
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task EnsureAnotherUsableAccountAdminExistsAsync(
        Database db, Guid accountAdminRoleId, Guid excludingUserId, DateTimeOffset now, CancellationToken ct)
    {
        var others = await db.UserRoles.AsNoTracking()
            .CountAsync(ur =>
                ur.RoleId == accountAdminRoleId &&
                ur.UserId != excludingUserId &&
                db.Users.Any(u =>
                    u.Id == ur.UserId &&
                    u.Enabled &&
                    !u.PendingActivation &&
                    (u.AccessExpiresAt == null || u.AccessExpiresAt > now) &&
                    (u.LockoutEnd == null || u.LockoutEnd <= now)), ct);
        if (others == 0)
            throw new InvalidOperationException("Cannot disable or demote the last usable AccountAdmin without --allow-last-admin");
    }
}
