using System.Security.Cryptography;
using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Identity;

public sealed record IssuedCredential(AccountCredential Record, string PlaintextCode);

public sealed record RedeemResult(bool Succeeded, string? ErrorCode, int StatusCode);

public static class AccountLifecycleService
{
    public static string GenerateOneTimeCode()
    {
        // 32 cryptographically random bytes -> 43-char URL-safe base64 (256 bits of entropy).
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        return raw;
    }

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

        // Revoke any superseded active credentials for this target user.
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
        var tokenHashes = await db.Sessions
            .Where(s => s.UserId == userId)
            .Select(s => s.TokenHash)
            .ToListAsync(ct);

        if (tokenHashes.Count > 0)
            await db.Sessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(ct);

        if (revokeCredentials)
        {
            await db.AccountCredentials
                .Where(c => c.TargetUserId == userId && c.ConsumedAt == null && c.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);
        }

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

        List<string> evictedHashes;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            // Row-level FOR UPDATE lock guarantees strictly one concurrent redemption wins.
            var credential = await db.AccountCredentials
                .FromSqlInterpolated($"""
                    SELECT * FROM "AccountCredentials"
                    WHERE "SecretHash" = {secretHash}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(ct);

            if (credential is null ||
                !string.Equals(credential.Purpose, expectedPurpose, StringComparison.Ordinal) ||
                credential.ConsumedAt is not null ||
                credential.RevokedAt is not null ||
                credential.ExpiresAt <= now)
            {
                return new(false, "invalid_or_expired_credential", StatusCodes.Status400BadRequest);
            }

            var user = await db.Users
                .FromSqlInterpolated($"""
                    SELECT * FROM "AspNetUsers"
                    WHERE "Id" = {credential.TargetUserId}
                    FOR UPDATE
                    """)
                .SingleOrDefaultAsync(ct);

            var expectedPending = expectedPurpose == AccountRoles.PurposeActivation;
            if (user is null ||
                !string.Equals(user.NormalizedUserName, normalizedUser, StringComparison.Ordinal) ||
                !user.Enabled ||
                user.IsExpiredAt(now) ||
                user.PendingActivation != expectedPending ||
                !string.Equals(user.SecurityStamp, credential.TargetSecurityStamp, StringComparison.Ordinal))
            {
                return new(false, "invalid_or_expired_credential", StatusCodes.Status400BadRequest);
            }

            // Validate password policy only AFTER credential & target ownership are proven so password-contains-username cannot be used as an enumeration oracle.
            var passwordError = PasswordPolicy.Validate(newPassword, user.UserName);
            if (passwordError is not null)
                return new(false, passwordError, StatusCodes.Status400BadRequest);

            credential.ConsumedAt = now;
            user.PasswordHash = users.PasswordHasher.HashPassword(user, newPassword);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
            if (expectedPending)
                user.PendingActivation = false;
            user.AccountVersion++;

            evictedHashes = await RevokeAllSessionsAndCredentialsAsync(db, user.Id, now, revokeCredentials: false, ct);
            await db.AccountCredentials
                .Where(c => c.TargetUserId == user.Id && c.Id != credential.Id && c.ConsumedAt == null && c.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevokedAt, now), ct);

            db.SecurityEvents.Add(new SecurityEvent
            {
                ActorId = user.Id,
                TargetUserId = user.Id,
                Action = expectedPending ? "activation_completed" : "password_reset_completed",
                Result = "succeeded",
                At = now
            });

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        EvictFromIndex(sessionIndex, evictedHashes);
        return new(true, null, StatusCodes.Status204NoContent);
    }

    public static TimeSpan ReadResetTtl(IConfiguration configuration)
    {
        if (int.TryParse(configuration["AccountRecovery:ResetTtlMinutes"], out var mins) && mins is >= 15 and <= 30)
            return TimeSpan.FromMinutes(mins);
        return AccountRoles.DefaultResetTtl;
    }

    public static TimeSpan ReadActivationTtl(IConfiguration configuration)
    {
        if (int.TryParse(configuration["AccountRecovery:ActivationTtlHours"], out var hours) && hours is >= 1 and <= 72)
            return TimeSpan.FromHours(hours);
        return AccountRoles.DefaultActivationTtl;
    }
}
