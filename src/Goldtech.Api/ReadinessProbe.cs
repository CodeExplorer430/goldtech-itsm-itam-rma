using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api;

public enum ReadinessStatus
{
    Unready,
    Ready,
    MaintenanceBootstrap
}

// Caches DB readiness briefly behind a single-flight lock so public /health/ready
// probes cannot wake or exhaust Neon PostgreSQL on every HTTP request.
public sealed class ReadinessProbe : IDisposable
{
    public static readonly TimeSpan ReadyTtl = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan UnreadyTtl = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan HealthcheckTimeout = TimeSpan.FromSeconds(8);

    private sealed record CacheEntry(bool Ready, long Timestamp);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IConfiguration? _configuration;
    private readonly Func<CancellationToken, Task<bool>>? _probeOverride;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CacheEntry? _cached;

    [ActivatorUtilitiesConstructor]
    public ReadinessProbe(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        IConfiguration configuration)
        : this(scopeFactory, timeProvider, probeOverride: null, configuration: configuration)
    {
    }

    public ReadinessProbe(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        Func<CancellationToken, Task<bool>>? probeOverride = null,
        IConfiguration? configuration = null)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _probeOverride = probeOverride;
        _configuration = configuration;
    }

    public async Task<ReadinessStatus> CheckAsync(CancellationToken cancellationToken)
    {
        if (_configuration is not null &&
            MaintenanceBarrierPolicy.IsClosedBootstrapActive(_configuration, _timeProvider))
        {
            return ReadinessStatus.MaintenanceBootstrap;
        }

        if (TryGetCached(out var cached))
            return cached ? ReadinessStatus.Ready : ReadinessStatus.Unready;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (TryGetCached(out cached))
                return cached ? ReadinessStatus.Ready : ReadinessStatus.Unready;

            using var probeCts = new CancellationTokenSource(ProbeTimeout);
            var ready = await ProbeDatabaseAsync(probeCts.Token);
            Volatile.Write(ref _cached, new CacheEntry(ready, _timeProvider.GetTimestamp()));
            return ready ? ReadinessStatus.Ready : ReadinessStatus.Unready;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken) =>
        await CheckAsync(cancellationToken) != ReadinessStatus.Unready;

    private bool TryGetCached(out bool ready)
    {
        var entry = Volatile.Read(ref _cached);
        if (entry is not null)
        {
            var ttl = entry.Ready ? ReadyTtl : UnreadyTtl;
            if (_timeProvider.GetElapsedTime(entry.Timestamp) < ttl)
            {
                ready = entry.Ready;
                return true;
            }
        }
        ready = false;
        return false;
    }

    private async Task<bool> ProbeDatabaseAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_probeOverride is not null)
                return await _probeOverride(cancellationToken);

            await using var scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<Database>();
            return await db.Database.CanConnectAsync(cancellationToken) &&
                   !(await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any();
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose() => _gate.Dispose();
}
