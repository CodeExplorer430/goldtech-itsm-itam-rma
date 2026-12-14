using System.Security.Cryptography;
using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Goldtech.Api.Identity;

public sealed record IssuedCredential(AccountCredential Record, string PlaintextCode);

public sealed record RedeemResult(bool Succeeded, string? ErrorCode, int StatusCode);

/// <summary>
/// Canonical per-account lock order across all identity mutations (deadlock-free):
///   1. Clear ChangeTracker before transaction so FOR UPDATE never returns stale tracked entities.
///   2. Lock AspNetUsers row FOR UPDATE first.
///   3. Mutate child tables strictly in order: AccountCredentials -> AspNetUserRoles -> Sessions -> SecurityEvents.
/// </summary>
public static class AccountLifecycleService
{
    public static string GenerateOneTimeCode()
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return raw;
    }

    public static Task<User?> LockUserForUpdateAsync(Database db, Guid userId, CancellationToken ct) =>
        db.Users
            .FromSqlInterpolated($"""SELECT * FROM "AspNetUsers" WHERE "Id" = {userId} FOR UPDATE""")
            .SingleOrDefaultAsync(ct);

    public static async Task<IssuedCredential> IssueCredentialAsync(
        Database db,
        User target,
        Guid issuedByUserId,
        string purpose,
        TimeSpan ttl,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (purpose is not (AccountRoles.PurposeActivation or AccountRoles.PurposePasswordReset))
            throw new ArgumentOutOfRangeException(nameof(purpose));

        // Caller must already hold the AspNetUsers row lock for target.Id.
        await db.AccountCredentials
            .Where(c => c.TargetUserId == target.Id && c.ConsumedAt == null && c.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);

        var plaintext = GenerateOneTimeCode();
        var record = new AccountCredential
        {
            Id = Guid.NewGuid(),
            TargetUserId = target.Id,
            IssuedByUserId = issuedByUserId,
            Purpose = purpose,
            SecretHash = SessionAuth.Hash(plaintext),
            TargetSecurityStamp = target.SecurityStamp ?? "",
            IssuedAt = now,
            ExpiresAt = now.Add(ttl)
        };
        db.AccountCredentials.Add(record);
        return new IssuedCredential(record, plaintext);
    }

    public static async Task<List<string>> RevokeAllSessionsAndCredentialsAsync(
        Database db,
        Guid userId,
        DateTimeOffset now,
        bool revokeCredentials,
        CancellationToken ct)
    {
        // Canonical lock order: AccountCredentials before Sessions (after AspNetUsers FOR UPDATE).
        if (revokeCredentials)
        {
            await db.AccountCredentials
                .Where(c => c.TargetUserId == userId && c.ConsumedAt == null && c.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);
        }

        var tokenHashes = await db.Sessions
            .Where(s => s.UserId == userId)
            .Select(s => s.TokenHash)
            .ToListAsync(ct);

        if (tokenHashes.Count > 0)
            await db.Sessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);

        return tokenHashes;
    }

    public static void EvictFromIndex(ActiveSessionRateLimitIndex sessionIndex, IEnumerable<string> tokenHashes)
    {
        foreach (var hash in tokenHashes)
            sessionIndex.Remove(hash);
    }

    public static async Task<RedeemResult> RedeemCredentialAsync(
        Database db,
        UserManager<User> users,
        ActiveSessionRateLimitIndex sessionIndex,
        TimeProvider clock,
        string? username,
        string? code,
        string? newPassword,
        string expectedPurpose,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > 256 ||
            string.IsNullOrWhiteSpace(code) || code.Length > 256 ||
            string.IsNullOrEmpty(newPassword) || newPassword.Length > PasswordPolicy.MaxLength ||
            InputText.HasAnyNul(username, code, newPassword))
        {
            return new(false, "invalid_or_expired_credential", StatusCodes.Status400BadRequest);
        }

        var now = clock.GetUtcNow();
        var trimmedCode = code.Trim();
        var secretHash = SessionAuth.Hash(trimmedCode);
        var normalizedUser = users.NormalizeName(username.Trim());

        // Unlocked lookup to identify target account so we can lock AspNetUsers BEFORE AccountCredentials (canonical order).
        var targetUserId = await db.AccountCredentials.AsNoTracking()
            .Where(c => c.SecretHash == secretHash)
            .Select(c => (Guid?)c.TargetUserId)
            .SingleOrDefaultAsync(ct);
        if (targetUserId is null)
            return new(false, "invalid_or_expired_credential", StatusCodes.Status400BadRequest);

        List<string> evictedHashes;
        var failAction = expectedPurpose == AccountRoles.PurposeActivation ? "activation_failed" : "password_reset_failed";

        db.ChangeTracker.Clear();
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Step 1: Lock AspNetUsers FIRST (matches change-password, logout-all, and AccountAdmin mutations).
            var user = await LockUserForUpdateAsync(db, targetUserId.Value, ct);

            // Step 2: Lock the matching AccountCredential SECOND and re-verify all state under lock.
            var credential = await db.AccountCredentials
                .FromSqlInterpolated($"""
                    SELECT * FROM "AccountCredentials"
                    WHERE "SecretHash" = {secretHash} AND "TargetUserId" = {targetUserId.Value}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(ct);

            if (credential is null ||
                user is null ||
                !string.Equals(credential.Purpose, expectedPurpose, StringComparison.Ordinal) ||
                credential.ConsumedAt is not null ||
                credential.RevokedAt is not null ||
                credential.ExpiresAt <= now)
            {
                return new(false, "invalid_or_expired_credential", StatusCodes.Status400BadRequest);
            }

            var isAccountAdmin = await db.UserRoles.AsNoTracking()
                .AnyAsync(ur => ur.UserId == user.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.NormalizedName == "ACCOUNTADMIN"), ct);
            var expectedPending = expectedPurpose == AccountRoles.PurposeActivation;

            if (!string.Equals(user.NormalizedUserName, normalizedUser, StringComparison.Ordinal) ||
                !user.Enabled ||
                user.IsProtected ||
                isAccountAdmin ||
                user.IsExpiredAt(now) ||
                user.PendingActivation != expectedPending ||
                !string.Equals(user.SecurityStamp, credential.TargetSecurityStamp, StringComparison.Ordinal))
            {
                var deniedAction = user.IsExpiredAt(now) ? "access_expired_denied" : failAction;
                db.SecurityEvents.Add(new SecurityEvent
                {
                    ActorId = user.Id, TargetUserId = user.Id, Action = deniedAction, Result = "denied", At = now
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new(false, "invalid_or_expired_credential", StatusCodes.Status400BadRequest);
            }

            // Validate password policy only AFTER credential & target ownership are proven (no enumeration oracle).
            var passwordError = PasswordPolicy.Validate(newPassword, user.UserName);
            if (passwordError is not null)
            {
                db.SecurityEvents.Add(new SecurityEvent
                {
                    ActorId = user.Id, TargetUserId = user.Id, Action = failAction, Result = "failed", Detail = passwordError, At = now
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return new(false, passwordError, StatusCodes.Status400BadRequest);
            }

            credential.ConsumedAt = now;
            user.PasswordHash = users.PasswordHasher.HashPassword(user, newPassword);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            user.AccountVersion++;
            if (expectedPurpose == AccountRoles.PurposeActivation)
                user.PendingActivation = false;
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;

            // Revoke any other active credentials for this user (Step 2 table) before Sessions (Step 3 table).
            await db.AccountCredentials
                .Where(c => c.TargetUserId == user.Id && c.Id != credential.Id && c.ConsumedAt == null && c.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);

            evictedHashes = await RevokeAllSessionsAndCredentialsAsync(db, user.Id, now, revokeCredentials: false, ct);

            var action = expectedPurpose == AccountRoles.PurposeActivation ? "activation_completed" : "password_reset_completed";
            db.SecurityEvents.Add(new SecurityEvent
            {
                ActorId = user.Id,
                TargetUserId = user.Id,
                Action = action,
                Result = "succeeded",
                At = now
            });

            try
            {
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new(false, "invalid_or_expired_credential", StatusCodes.Status400BadRequest);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DeadlockDetected)
            {
                return new(false, "concurrency_conflict", StatusCodes.Status409Conflict);
            }
        }

        EvictFromIndex(sessionIndex, evictedHashes);
        return new(true, null, StatusCodes.Status204NoContent);
    }

    public static TimeSpan ReadResetTtl(IConfiguration configuration)
    {
        var minutes = configuration.GetValue<int?>("AccountRecovery:ResetCodeTtlMinutes") ?? 20;
        minutes = Math.Clamp(minutes, 15, 30);
        return TimeSpan.FromMinutes(minutes);
    }

    public static TimeSpan ReadActivationTtl(IConfiguration configuration)
    {
        var hours = configuration.GetValue<int?>("AccountRecovery:ActivationCodeTtlHours") ?? 24;
        hours = Math.Clamp(hours, 1, 72);
        return TimeSpan.FromHours(hours);
    }
}
