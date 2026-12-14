using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Data;

public sealed record CleanupSweepResult(
    int DeletedSessions,
    int DeletedCommands,
    int SessionBatches,
    int CommandBatches,
    bool SkippedMaintenanceBarrier,
    bool SkippedConcurrent,
    int DeletedAccountCredentials = 0,
    int AccountCredentialBatches = 0);

public sealed class ExpiredRecordCleanupRunner(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<ExpiredRecordCleanupRunner> logger) : IDisposable
{
    public const int DefaultBatchSize = 500;
    public const int DefaultMaxBatchesPerSweep = 20;
    public static readonly long AdvisoryLockKey =
        BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes("goldtech/retention/expired-records-v1")), 0);

    private readonly SemaphoreSlim _gate = new(1, 1);

    public static bool IsMaintenanceBarrierActive(IConfiguration configuration)
    {
        var mode = configuration["MaintenanceBarrier:Mode"]?.Trim();
        return !string.IsNullOrEmpty(mode) && !mode.Equals("off", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<CleanupSweepResult> RunSweepAsync(CancellationToken cancellationToken)
    {
        if (IsMaintenanceBarrierActive(configuration))
            return new(0, 0, 0, 0, SkippedMaintenanceBarrier: true, SkippedConcurrent: false);

        if (!await _gate.WaitAsync(0, cancellationToken))
            return new(0, 0, 0, 0, SkippedMaintenanceBarrier: false, SkippedConcurrent: true);

        try
        {
            if (IsMaintenanceBarrierActive(configuration))
                return new(0, 0, 0, 0, SkippedMaintenanceBarrier: true, SkippedConcurrent: false);

            var batchSize = ReadClampedInt("Retention:BatchSize", DefaultBatchSize, 1, 5000);
            var maxBatches = ReadClampedInt("Retention:MaxBatchesPerSweep", DefaultMaxBatchesPerSweep, 1, 1000);

            var (deletedSessions, sessionBatches, skippedBarrier, skippedLock) =
                await PurgeTableAsync(PurgeTarget.Sessions, batchSize, maxBatches, cancellationToken);
            if (skippedBarrier || skippedLock)
                return new(deletedSessions, 0, sessionBatches, 0, skippedBarrier, skippedLock);

            var (deletedCommands, commandBatches, cmdSkippedBarrier, cmdSkippedLock) =
                await PurgeTableAsync(PurgeTarget.Commands, batchSize, maxBatches, cancellationToken);
            if (cmdSkippedBarrier || cmdSkippedLock)
                return new(deletedSessions, deletedCommands, sessionBatches, commandBatches, cmdSkippedBarrier, cmdSkippedLock);

            var (deletedCredentials, credBatches, credSkippedBarrier, credSkippedLock) =
                await PurgeTableAsync(PurgeTarget.AccountCredentials, batchSize, maxBatches, cancellationToken);

            if (deletedSessions > 0 || deletedCommands > 0 || deletedCredentials > 0)
            {
                logger.LogInformation(
                    "Expired record retention deleted {DeletedSessions} sessions ({SessionBatches} batches), {DeletedCommands} commands ({CommandBatches} batches), and {DeletedCredentials} credentials ({CredentialBatches} batches)",
                    deletedSessions, sessionBatches, deletedCommands, commandBatches, deletedCredentials, credBatches);
            }

            return new(deletedSessions, deletedCommands, sessionBatches, commandBatches, credSkippedBarrier, credSkippedLock, deletedCredentials, credBatches);
        }
        finally
        {
            _gate.Release();
        }
    }

    private enum PurgeTarget { Sessions, Commands, AccountCredentials }

    private async Task<(int Deleted, int Batches, bool SkippedBarrier, bool SkippedLock)> PurgeTableAsync(
        PurgeTarget target,
        int batchSize,
        int maxBatches,
        CancellationToken cancellationToken)
    {
        var totalDeleted = 0;
        var batches = 0;

        for (var i = 0; i < maxBatches; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsMaintenanceBarrierActive(configuration))
                return (totalDeleted, batches, true, false);

            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

            var acquired = await db.Database
                .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({AdvisoryLockKey}) AS \"Value\"")
                .SingleAsync(cancellationToken);
            if (!acquired)
                return (totalDeleted, batches, false, true);

            var cutoff = timeProvider.GetUtcNow();
            var terminalCutoff = cutoff.AddHours(-24);
            // Uses only SELECT and DELETE grants owned by goldtech_runtime; never touches active/unexpired rows or audit tables.
            var deleted = target switch
            {
                PurgeTarget.Sessions => await db.Database.ExecuteSqlInterpolatedAsync($"""
                    WITH expired AS (
                        SELECT "Id" FROM "Sessions"
                        WHERE "ExpiresAt" <= {cutoff}
                        ORDER BY "ExpiresAt", "Id"
                        LIMIT {batchSize}
                        FOR UPDATE SKIP LOCKED
                    )
                    DELETE FROM "Sessions" s
                    USING expired e
                    WHERE s."Id" = e."Id"
                    """, cancellationToken),
                PurgeTarget.Commands => await db.Database.ExecuteSqlInterpolatedAsync($"""
                    WITH expired AS (
                        SELECT "Id" FROM "Commands"
                        WHERE "ExpiresAt" <= {cutoff}
                        ORDER BY "ExpiresAt", "Id"
                        LIMIT {batchSize}
                    )
                    DELETE FROM "Commands" c
                    USING expired e
                    WHERE c."Id" = e."Id"
                    """, cancellationToken),
                _ => await db.Database.ExecuteSqlInterpolatedAsync($"""
                    WITH expired AS (
                        SELECT "Id" FROM "AccountCredentials"
                        WHERE "ExpiresAt" <= {cutoff}
                           OR "ConsumedAt" <= {terminalCutoff}
                           OR "RevokedAt" <= {terminalCutoff}
                        ORDER BY "ExpiresAt", "Id"
                        LIMIT {batchSize}
                        FOR UPDATE SKIP LOCKED
                    )
                    DELETE FROM "AccountCredentials" ac
                    USING expired e
                    WHERE ac."Id" = e."Id"
                    """, cancellationToken)
            };

            await tx.CommitAsync(cancellationToken);
            batches++;
            totalDeleted += deleted;

            if (deleted < batchSize)
                break;
        }

        return (totalDeleted, batches, false, false);
    }

    private int ReadClampedInt(string key, int fallback, int min, int max) =>
        int.TryParse(configuration[key], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, min, max)
            : fallback;

    public void Dispose() => _gate.Dispose();
}

public sealed class ExpiredRecordCleanupService(
    ExpiredRecordCleanupRunner runner,
    IConfiguration configuration,
    TimeProvider timeProvider,
    ILogger<ExpiredRecordCleanupService> logger) : BackgroundService
{
    public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DefaultSweepInterval = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.Equals(configuration["Retention:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
            return;

        var initialDelay = ReadDuration("Retention:InitialDelaySeconds", DefaultInitialDelay, minSeconds: 0, maxSeconds: 3600);
        var sweepInterval = ReadDuration("Retention:SweepIntervalSeconds", DefaultSweepInterval, minSeconds: 5, maxSeconds: 86400);

        try
        {
            if (initialDelay > TimeSpan.Zero)
                await Task.Delay(initialDelay, timeProvider, stoppingToken);

            await RunSafeSweepAsync(stoppingToken);

            using var timer = new PeriodicTimer(sweepInterval, timeProvider);
            while (await timer.WaitForNextTickAsync(stoppingToken))
                await RunSafeSweepAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    public async Task<CleanupSweepResult?> RunSafeSweepAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await runner.RunSweepAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Expired record retention sweep failed cleanly ({ExceptionType}); will retry on next interval", ex.GetType().Name);
            return null;
        }
    }

    private TimeSpan ReadDuration(string key, TimeSpan fallback, int minSeconds, int maxSeconds) =>
        int.TryParse(configuration[key], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? TimeSpan.FromSeconds(Math.Clamp(parsed, minSeconds, maxSeconds))
            : fallback;
}
