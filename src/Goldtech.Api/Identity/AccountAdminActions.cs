using Goldtech.Api.Data;
using Goldtech.Api.Security;

namespace Goldtech.Api.Identity;

internal static class AccountAdminActions
{
    internal static void MapLifecycleActions(RouteGroupBuilder g)
    {
        g.MapPost("/{id:guid}/activation", async (Guid id, HttpContext c, Database db, IConfiguration config, TimeProvider clock) =>
        {
            if (!AccountAdminEndpoints.TryParseIfMatch(c, out var expectedVersion))
                return AccountAdminEndpoints.Problem(412, "precondition_required", "Current If-Match version is required");

            var now = clock.GetUtcNow();
            User target;
            IssuedCredential issued;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, _, targetErr) = await AccountAdminEndpoints.LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;
                if (!target.PendingActivation || !target.Enabled || target.IsExpiredAt(now))
                    return AccountAdminEndpoints.Problem(409, "invalid_account_state", "Activation can only be issued for enabled, non-expired accounts pending activation");

                issued = await AccountLifecycleService.IssueCredentialAsync(
                    db, target, AccountAdminEndpoints.ActorId(c), AccountRoles.PurposeActivation, AccountLifecycleService.ReadActivationTtl(config), now, c.RequestAborted);
                target.AccountVersion++;
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                db.SecurityEvents.Add(new SecurityEvent { ActorId = AccountAdminEndpoints.ActorId(c), TargetUserId = target.Id, Action = "activation_issued", Result = "succeeded", At = now });
                if (await AccountAdminEndpoints.TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }

            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.Created($"/api/v1/accounts/{target.Id}/activation", new IssuedCodeResponse(issued.PlaintextCode, issued.Record.ExpiresAt, AccountRoles.PurposeActivation));
        });

        g.MapPost("/{id:guid}/password-reset", async (Guid id, IssuePasswordResetRequest? input, HttpContext c, Database db, IConfiguration config, TimeProvider clock) =>
        {
            if (!AccountAdminEndpoints.TryParseIfMatch(c, out var expectedVersion))
                return AccountAdminEndpoints.Problem(412, "precondition_required", "Current If-Match version is required");
            if (input?.VerificationConfirmed != true)
                return AccountAdminEndpoints.Problem(400, "verification_required", "Administrator confirmation of external identity verification is required before issuing a reset code");
            if (AccountAdminEndpoints.ValidateVerificationChannel(input.VerificationChannel, out var channel) is not null)
                return AccountAdminEndpoints.Problem(400, "invalid_verification_channel", "Verification channel must be WalkIn, Phone, VoIP, Viber, or Other");
            if (AccountAdminEndpoints.ValidateOptionalText(input.Reason, 120, out var reason) is not null)
                return AccountAdminEndpoints.Problem(400, "invalid_reason", "Invalid recovery reason");

            var now = clock.GetUtcNow();
            User target;
            IssuedCredential issued;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, _, targetErr) = await AccountAdminEndpoints.LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;
                if (target.PendingActivation || !target.Enabled || target.IsExpiredAt(now))
                    return AccountAdminEndpoints.Problem(409, "invalid_account_state", "Password reset can only be issued for active, enabled, non-expired accounts");

                issued = await AccountLifecycleService.IssueCredentialAsync(
                    db, target, AccountAdminEndpoints.ActorId(c), AccountRoles.PurposePasswordReset, AccountLifecycleService.ReadResetTtl(config), now, c.RequestAborted);
                target.AccountVersion++;
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                var detail = $"verified=true;channel={channel ?? "Unspecified"}" + (reason is null ? "" : $";reason={reason}");
                if (detail.Length > 200) detail = detail[..200];
                db.SecurityEvents.Add(new SecurityEvent { ActorId = AccountAdminEndpoints.ActorId(c), TargetUserId = target.Id, Action = "password_reset_issued", Result = "succeeded", Detail = detail, At = now });
                if (await AccountAdminEndpoints.TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }

            c.Response.Headers.CacheControl = "no-store";
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.Created($"/api/v1/accounts/{target.Id}/password-reset", new IssuedCodeResponse(issued.PlaintextCode, issued.Record.ExpiresAt, AccountRoles.PurposePasswordReset));
        });

        g.MapPost("/{id:guid}/unlock", async (Guid id, HttpContext c, Database db, TimeProvider clock) =>
        {
            if (!AccountAdminEndpoints.TryParseIfMatch(c, out var expectedVersion))
                return AccountAdminEndpoints.Problem(412, "precondition_required", "Current If-Match version is required");

            var now = clock.GetUtcNow();
            User target;
            string[] roles;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, loadedRoles, targetErr) = await AccountAdminEndpoints.LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;
                roles = loadedRoles;
                target.LockoutEnd = null;
                target.AccessFailedCount = 0;
                target.AccountVersion++;
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                db.SecurityEvents.Add(new SecurityEvent { ActorId = AccountAdminEndpoints.ActorId(c), TargetUserId = target.Id, Action = "account_unlocked", Result = "succeeded", At = now });
                if (await AccountAdminEndpoints.TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.Ok(AccountAdminEndpoints.ToSummary(target, roles, now));
        });

        g.MapPost("/{id:guid}/disable", async (Guid id, AccountActionReasonRequest? input, HttpContext c, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            if (!AccountAdminEndpoints.TryParseIfMatch(c, out var expectedVersion))
                return AccountAdminEndpoints.Problem(412, "precondition_required", "Current If-Match version is required");
            if (AccountAdminEndpoints.ValidateOptionalText(input?.Reason, 180, out var reason) is not null)
                return AccountAdminEndpoints.Problem(400, "invalid_reason", "Invalid disablement reason");

            var now = clock.GetUtcNow();
            User target;
            string[] roles;
            AccountResponsibilities responsibilities;
            List<string> evicted;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, loadedRoles, targetErr) = await AccountAdminEndpoints.LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;
                roles = loadedRoles;
                responsibilities = await AccountAdminEndpoints.ComputeResponsibilitiesAsync(db, target.Id, now, c.RequestAborted);
                target.Enabled = false;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                evicted = await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, target.Id, now, revokeCredentials: true, c.RequestAborted);
                db.SecurityEvents.Add(new SecurityEvent { ActorId = AccountAdminEndpoints.ActorId(c), TargetUserId = target.Id, Action = "account_disabled", Result = "succeeded", Detail = reason is null ? null : $"reason={reason}", At = now });
                if (await AccountAdminEndpoints.TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }
            AccountLifecycleService.EvictFromIndex(sessionIndex, evicted);
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.Ok(new DisableAccountResponse(AccountAdminEndpoints.ToSummary(target, roles, now), responsibilities with { ActiveSessions = 0 }));
        });

        g.MapPost("/{id:guid}/reactivate", async (Guid id, ReactivateAccountRequest? input, HttpContext c, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            if (!AccountAdminEndpoints.TryParseIfMatch(c, out var expectedVersion))
                return AccountAdminEndpoints.Problem(412, "precondition_required", "Current If-Match version is required");
            if (AccountAdminEndpoints.ValidateOptionalText(input?.Reason, 180, out var reason) is not null)
                return AccountAdminEndpoints.Problem(400, "invalid_reason", "Invalid reactivation reason");

            var now = clock.GetUtcNow();
            if (input?.AccessExpiresAt is not null && input.AccessExpiresAt <= now)
                return AccountAdminEndpoints.Problem(400, "invalid_access_expiry", "Access expiry must be in the future");

            User target;
            string[] roles;
            List<string> evicted;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, loadedRoles, targetErr) = await AccountAdminEndpoints.LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;
                roles = loadedRoles;
                target.Enabled = true;
                if (input?.ClearAccessExpiresAt == true) target.AccessExpiresAt = null;
                else if (input?.AccessExpiresAt is not null) target.AccessExpiresAt = input.AccessExpiresAt;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                evicted = await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, target.Id, now, revokeCredentials: true, c.RequestAborted);
                db.SecurityEvents.Add(new SecurityEvent { ActorId = AccountAdminEndpoints.ActorId(c), TargetUserId = target.Id, Action = "account_reactivated", Result = "succeeded", Detail = reason is null ? null : $"reason={reason}", At = now });
                if (await AccountAdminEndpoints.TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }
            AccountLifecycleService.EvictFromIndex(sessionIndex, evicted);
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.Ok(AccountAdminEndpoints.ToSummary(target, roles, now));
        });

        g.MapPost("/{id:guid}/revoke-sessions", async (Guid id, HttpContext c, Database db, ActiveSessionRateLimitIndex sessionIndex, TimeProvider clock) =>
        {
            if (!AccountAdminEndpoints.TryParseIfMatch(c, out var expectedVersion))
                return AccountAdminEndpoints.Problem(412, "precondition_required", "Current If-Match version is required");

            var now = clock.GetUtcNow();
            User target;
            List<string> evicted;
            db.ChangeTracker.Clear();
            await using (var tx = await db.Database.BeginTransactionAsync(c.RequestAborted))
            {
                var (locked, _, targetErr) = await AccountAdminEndpoints.LockManageableTargetInTransactionAsync(c, db, now, id, expectedVersion, tx);
                if (targetErr is not null) return targetErr;
                target = locked!;
                target.SecurityStamp = Guid.NewGuid().ToString("N");
                target.ConcurrencyStamp = Guid.NewGuid().ToString();
                target.AccountVersion++;
                evicted = await AccountLifecycleService.RevokeAllSessionsAndCredentialsAsync(db, target.Id, now, revokeCredentials: false, c.RequestAborted);
                db.SecurityEvents.Add(new SecurityEvent { ActorId = AccountAdminEndpoints.ActorId(c), TargetUserId = target.Id, Action = "sessions_revoked", Result = "succeeded", At = now });
                if (await AccountAdminEndpoints.TrySaveAndCommitAsync(db, tx, c.RequestAborted) is { } saveErr) return saveErr;
            }
            AccountLifecycleService.EvictFromIndex(sessionIndex, evicted);
            c.Response.Headers.ETag = $"\"{target.AccountVersion}\"";
            return Results.NoContent();
        });
    }
}
