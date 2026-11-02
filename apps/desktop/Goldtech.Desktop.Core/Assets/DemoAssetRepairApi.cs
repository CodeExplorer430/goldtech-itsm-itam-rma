using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// DEMO / TEST ONLY, for the PROPOSED (issue #8) contract. In-memory synthetic data that mimics the rules the client expects
/// the server to enforce (ETag 412, idempotent replay, part uniqueness, removed part must be installed, internal asset vs
/// customer product). It is NOT evidence of backend behavior. Hooks: <see cref="NextError"/> injects one failure,
/// <see cref="Gate"/> holds writes, <see cref="ReadGate"/> holds asset reads (ignoring cancellation, like a slow server),
/// <see cref="BumpVersion"/> simulates another editor.
/// </summary>
public sealed class DemoAssetRepairApi : IAssetRepairApi
{
    public static readonly InternalAssetKey LaptopTag = new("GT-DEMO-0001");
    public static readonly InternalAssetKey DesktopTag = new("GT-DEMO-0002");

    /// <summary>A customer product identifier known to the demo server. It is never an internal asset (ADR-0003).</summary>
    public const string CustomerProductSerial = "CP-DEMO-7001";

    /// <summary>Spare part not installed anywhere.</summary>
    public const string SpareSsdSerial = "DEMO-SSD-0900";

    /// <summary>Part already installed in <see cref="DesktopTag"/>; installing it elsewhere must be rejected.</summary>
    public const string DesktopSsdSerial = "DEMO-SSD-0200";

    public const string LaptopSsdSerial = "DEMO-SSD-0100";

    private static readonly Guid Admin = new("00000000-0000-0000-0000-0000000000c1");
    private readonly object _lock = new();
    private readonly Dictionary<string, AssetState> _assets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, RepairRecord> _repairs = [];
    private readonly Dictionary<string, (string Signature, RepairRecord Result)> _replay = [];
    private readonly List<RepairWorkItem> _work = [];
    private long _eventId;

    public DemoAssetRepairApi()
    {
        var laptop = Seed(LaptopTag, "Synthetic demo laptop", "14 inch, 16 GB RAM, 512 GB SSD", "Demo user A", "Demo office, floor 1");
        laptop.Components["M.2 slot 1"] = new InstalledComponent("M.2 slot 1", "SSD", LaptopSsdSerial);
        laptop.Components["SO-DIMM 1"] = new InstalledComponent("SO-DIMM 1", "RAM", "DEMO-RAM-0101");
        laptop.Maintenance.Add(new MaintenanceEntry(++_eventId, DateTimeOffset.UtcNow.AddDays(-40), Admin, "Fan cleaned"));
        laptop.History.Add(new ComponentHistoryEntry(++_eventId, DateTimeOffset.UtcNow.AddDays(-90), Admin, "install", "M.2 slot 1", null, LaptopSsdSerial, null));

        var desktop = Seed(DesktopTag, "Synthetic demo desktop", "Tower, 32 GB RAM, 1 TB SSD", "Demo user B", "Demo office, floor 2");
        desktop.Components["M.2 slot 1"] = new InstalledComponent("M.2 slot 1", "SSD", DesktopSsdSerial);

        _work.Add(new RepairWorkItem(DemoTicketApi.AssignedTicketId, "Laptop will not boot", LaptopTag));
        _work.Add(new RepairWorkItem(DemoTicketApi.InProgressTicketId, "Desktop storage replacement", DesktopTag));
    }

    public ApiError? NextError { get; set; }

    /// <summary>Number of writes that changed state (opened repairs and recorded component changes). Replays do not count.</summary>
    public int WriteCount { get; private set; }

    /// <summary>Number of component-change calls received, including rejected ones.</summary>
    public int ComponentChangeCalls { get; private set; }

    public Task? Gate { get; set; }

    public Task? ReadGate { get; set; }

    public void BumpVersion(Guid repairId)
    {
        lock (_lock)
        {
            var r = _repairs[repairId];
            _repairs[repairId] = r with { Version = r.Version + 1, ETag = $"\"{r.Version + 1}\"" };
        }
    }

    public Task<ApiResult<IReadOnlyList<RepairWorkItem>>> ListRepairWorkAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            return Task.FromResult(TakeError() is { } error
                ? ApiResult<IReadOnlyList<RepairWorkItem>>.Fail(error)
                : ApiResult<IReadOnlyList<RepairWorkItem>>.Ok([.. _work]));
        }
    }

    public async Task<ApiResult<InternalAssetDetail>> GetAssetAsync(InternalAssetKey asset, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ReadGate is { } gate)
        {
            await gate.ConfigureAwait(false); // deliberately ignores ct: a late answer must be discarded by the caller
        }

        lock (_lock)
        {
            if (TakeError() is { } error)
            {
                return ApiResult<InternalAssetDetail>.Fail(error);
            }

            if (string.Equals(asset.ServiceTag, CustomerProductSerial, StringComparison.OrdinalIgnoreCase))
            {
                return ApiResult<InternalAssetDetail>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "not_internal_asset"));
            }

            return _assets.TryGetValue(asset.ServiceTag, out var state)
                ? ApiResult<InternalAssetDetail>.Ok(Snapshot(state))
                : ApiResult<InternalAssetDetail>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));
        }
    }

    public async Task<ApiResult<RepairRecord>> OpenRepairAsync(Guid ticketId, InternalAssetKey asset, string idempotencyKey, CancellationToken ct)
    {
        await WaitGateAsync(ct).ConfigureAwait(false);
        lock (_lock)
        {
            if (TakeError() is { } error)
            {
                return ApiResult<RepairRecord>.Fail(error);
            }

            var signature = $"open|{ticketId}|{asset.ServiceTag}";
            if (Replay(idempotencyKey, signature) is { } replayed)
            {
                return replayed;
            }

            if (!_work.Any(w => w.TicketId == ticketId && w.Asset == asset))
            {
                return ApiResult<RepairRecord>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "asset_not_linked_to_ticket"));
            }

            var repair = _repairs.Values.FirstOrDefault(r => r.TicketId == ticketId && r.Asset == asset && r.Status == RepairStatus.Open);
            if (repair is null)
            {
                WriteCount++;
                repair = new RepairRecord(Guid.NewGuid(), ticketId, asset, RepairStatus.Open, 1, "\"1\"");
                _repairs[repair.Id] = repair;
            }

            _replay[idempotencyKey] = (signature, repair);
            return ApiResult<RepairRecord>.Ok(repair);
        }
    }

    public Task<ApiResult<RepairRecord>> GetRepairAsync(Guid repairId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (TakeError() is { } error)
            {
                return Task.FromResult(ApiResult<RepairRecord>.Fail(error));
            }

            return Task.FromResult(_repairs.TryGetValue(repairId, out var repair)
                ? ApiResult<RepairRecord>.Ok(repair)
                : ApiResult<RepairRecord>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found")));
        }
    }

    public async Task<ApiResult<RepairRecord>> RecordComponentChangeAsync(
        Guid repairId, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct)
    {
        await WaitGateAsync(ct).ConfigureAwait(false);
        lock (_lock)
        {
            ComponentChangeCalls++;
            if (TakeError() is { } error)
            {
                return ApiResult<RepairRecord>.Fail(error);
            }

            if (!_repairs.TryGetValue(repairId, out var repair))
            {
                return ApiResult<RepairRecord>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));
            }

            var signature = $"component|{repairId}|{etag}|{change.Signature}";
            if (Replay(idempotencyKey, signature) is { } replayed)
            {
                return replayed;
            }

            if (etag != repair.ETag)
            {
                return ApiResult<RepairRecord>.Fail(new ApiError(ApiErrorKind.StaleVersion, Code: "stale_version"));
            }

            if (Validate(_assets[repair.Asset.ServiceTag], repair, change) is { } rejection)
            {
                return ApiResult<RepairRecord>.Fail(rejection);
            }

            // Atomic: removal and installation are written together inside the lock, or not at all.
            var state = _assets[repair.Asset.ServiceTag];
            state.Components[change.Slot] = new InstalledComponent(change.Slot, change.Installed.Category, change.Installed.Serial);
            state.History.Add(new ComponentHistoryEntry(
                ++_eventId, DateTimeOffset.UtcNow, DemoTicketApi.TechnicianId, "replace", change.Slot, change.Removed.Serial, change.Installed.Serial, repairId));
            WriteCount++;
            var updated = repair with { Version = repair.Version + 1, ETag = $"\"{repair.Version + 1}\"" };
            _repairs[repairId] = updated;
            _replay[idempotencyKey] = (signature, updated);
            return ApiResult<RepairRecord>.Ok(updated);
        }
    }

    private ApiError? Validate(AssetState state, RepairRecord repair, ComponentChange change)
    {
        if (repair.Status != RepairStatus.Open)
        {
            return new ApiError(ApiErrorKind.Rejected, Code: "invalid_transition");
        }

        string[] required = [change.Slot, change.Removed.Category, change.Removed.Serial, change.Removed.Condition, change.Installed.Category, change.Installed.Serial];
        if (required.Any(string.IsNullOrWhiteSpace)
            || change.Verification.Any(v => v.Result == VerificationResult.NotRecorded || string.IsNullOrWhiteSpace(v.Check) || string.IsNullOrWhiteSpace(v.Evidence)))
        {
            return new ApiError(ApiErrorKind.Validation, Code: "invalid_component_change");
        }

        if (!state.Components.TryGetValue(change.Slot, out var current) || !string.Equals(current.Serial, change.Removed.Serial, StringComparison.OrdinalIgnoreCase))
        {
            return new ApiError(ApiErrorKind.Rejected, Code: "removed_part_not_installed");
        }

        var installedAnywhere = _assets.Values.SelectMany(a => a.Components.Values)
            .Any(c => string.Equals(c.Serial, change.Installed.Serial, StringComparison.OrdinalIgnoreCase));
        return installedAnywhere ? new ApiError(ApiErrorKind.Rejected, Code: "part_already_installed") : null;
    }

    private ApiResult<RepairRecord>? Replay(string key, string signature) =>
        !_replay.TryGetValue(key, out var prior) ? null
        : prior.Signature == signature ? ApiResult<RepairRecord>.Ok(prior.Result)
        : ApiResult<RepairRecord>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "idempotency_conflict"));

    private async Task WaitGateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Gate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }
    }

    private InternalAssetDetail Snapshot(AssetState state) => new(
        state.Asset,
        [.. state.Components.Values.OrderBy(c => c.Slot, StringComparer.Ordinal)],
        [.. state.History],
        [.. state.Maintenance],
        [.. _repairs.Values.Where(r => r.Asset == state.Asset.Key)]);

    private ApiError? TakeError()
    {
        var error = NextError;
        NextError = null;
        return error;
    }

    private AssetState Seed(InternalAssetKey key, string description, string specs, string user, string location)
    {
        var state = new AssetState(new InternalAsset(key, description, specs, user, location));
        _assets[key.ServiceTag] = state;
        return state;
    }

    private sealed class AssetState(InternalAsset asset)
    {
        public InternalAsset Asset { get; } = asset;

        public Dictionary<string, InstalledComponent> Components { get; } = new(StringComparer.Ordinal);

        public List<ComponentHistoryEntry> History { get; } = [];

        public List<MaintenanceEntry> Maintenance { get; } = [];
    }
}
