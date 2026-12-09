using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api;

// Caches DB readiness briefly behind a single-flight lock so public /health/ready
// probes cannot wake or exhaust Neon PostgreSQL on every HTTP request.
public sealed class ReadinessProbe(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    Func<CancellationToken, Task<bool>>? probeOverride = null) : IDisposable
{
    public static readonly TimeSpan ReadyTtl = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan UnreadyTtl = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(5);

    private sealed record CacheEntry(bool Ready, long Timestamp);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CacheEntry? _cached;

    public async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        if (TryGetCached(out var cached))
            return cached;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (TryGetCached(out cached))
                return cached;

            using var probeCts = new CancellationTokenSource(ProbeTimeout);
            var ready = await ProbeDatabaseAsync(probeCts.Token);
            Volatile.Write(ref _cached, new CacheEntry(ready, timeProvider.GetTimestamp()));
            return ready;
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool TryGetCached(out bool ready)
    {
        var entry = Volatile.Read(ref _cached);
        if (entry is not null)
        {
            var ttl = entry.Ready ? ReadyTtl : UnreadyTtl;
            if (timeProvider.GetElapsedTime(entry.Timestamp) < ttl)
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
            if (probeOverride is not null)
                return await probeOverride(cancellationToken);

            await using var scope = scopeFactory.CreateAsyncScope();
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
