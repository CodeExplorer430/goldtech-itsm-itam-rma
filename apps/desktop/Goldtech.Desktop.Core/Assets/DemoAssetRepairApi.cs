using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// DEMO / TEST ONLY. In-memory synthetic data that imitates the rules the published asset contract documents: a scoped list
/// (assigned or custody assets only), 404 for an inaccessible asset, 403 <c>technician_required</c> for a visible asset that is
/// not assigned, validation before authorization, idempotent replay before the version check, 412/428, installation and slot
/// uniqueness. It is NOT evidence of backend behavior. Hooks: <see cref="NextError"/> injects one failure, <see cref="Gate"/> holds
/// writes, <see cref="ReadGate"/> holds asset reads (ignoring cancellation, like a slow server), <see cref="BumpVersion"/>
/// simulates another editor.
/// </summary>
public sealed class DemoAssetRepairApi : IAssetRepairApi
{
    public static readonly InternalAssetId LaptopId = new(new Guid("0d000000-0000-4000-8000-000000000001"));
    public static readonly InternalAssetId DesktopId = new(new Guid("0d000000-0000-4000-8000-000000000002"));

    /// <summary>Visible to the demo user as custodian, but assigned to another technician: read-only.</summary>
    public static readonly InternalAssetId CustodyId = new(new Guid("0d000000-0000-4000-8000-000000000003"));

    /// <summary>Assigned to another technician only: the scoped server answers 404 to the demo user.</summary>
    public static readonly InternalAssetId HiddenId = new(new Guid("0d000000-0000-4000-8000-000000000004"));

    public const string LaptopTag = "GT-DEMO-0001";
    public const string DesktopTag = "GT-DEMO-0002";
    public const string CustodyTag = "GT-DEMO-0003";
    public const string HiddenTag = "GT-DEMO-0004";

    /// <summary>Synthetic QR token for <see cref="LaptopId"/> (64 hexadecimal characters, like the real format). Built at run time, not a literal.</summary>
    public static readonly string LaptopQrToken = string.Concat(Enumerable.Repeat("0123456789ABCDEF", 4));

    public const string LaptopSsdSerial = "DEMO-SSD-0100";
    public const string DesktopSsdSerial = "DEMO-SSD-0200";
    public const string SpareSsdSerial = "DEMO-SSD-0900";

    private static readonly Guid Admin = new("00000000-0000-0000-0000-0000000000c1");
    private static readonly Guid OtherTechnician = new("00000000-0000-0000-0000-0000000000d2");
    private static readonly Guid Me = DemoTicketApi.TechnicianId;

    private readonly object _lock = new();
    private readonly Dictionary<Guid, AssetState> _assets = [];
    private readonly Dictionary<string, (string Signature, InternalAsset Result)> _replay = [];
    private long _eventId;

    public DemoAssetRepairApi()
    {
        var laptop = Seed(LaptopId, LaptopTag, "Synthetic demo laptop", "14 inch, 16 GB RAM, 512 GB SSD", Me, Me);
        laptop.Install("M.2-1", "SSD", LaptopSsdSerial, Admin);
        laptop.Install("DIMM1", "RAM", "DEMO-RAM-0101", Admin);
        laptop.History.Add(new AssetHistoryEntry(++_eventId, DateTimeOffset.UtcNow.AddDays(-90), Admin, "register", null, null, null, 1));

        var desktop = Seed(DesktopId, DesktopTag, "Synthetic demo desktop", "Tower, 32 GB RAM, 1 TB SSD", null, Me);
        desktop.Install("M.2-1", "SSD", DesktopSsdSerial, Admin);

        Seed(CustodyId, CustodyTag, "Synthetic demo monitor workstation", "24 inch display", Me, OtherTechnician);
        Seed(HiddenId, HiddenTag, "Synthetic demo server", "Rack unit", null, OtherTechnician);
    }

    public ApiError? NextError { get; set; }

    /// <summary>Number of component changes that changed state. Replays and rejections do not count.</summary>
    public int WriteCount { get; private set; }

    /// <summary>Number of component-change calls received, including rejected ones.</summary>
    public int ComponentChangeCalls { get; private set; }

    public Task? Gate { get; set; }

    public Task? ReadGate { get; set; }

    public void BumpVersion(InternalAssetId id)
    {
        lock (_lock)
        {
            _assets[id.Value].Version++;
        }
    }

    public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? after, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (TakeError() is { } error)
            {
                return Task.FromResult(ApiResult<AssetListPage>.Fail(error));
            }

            var rows = _assets.Values.Where(Visible).OrderBy(a => a.Id).Where(a => after is null || a.Id.CompareTo(after.Value) > 0).Take(limit + 1).ToList();
            var items = rows.Take(limit).Select(View).ToList();
            return Task.FromResult(ApiResult<AssetListPage>.Ok(new AssetListPage(items, rows.Count > limit ? rows[limit - 1].Id : null)));
        }
    }

    public async Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ReadGate is { } gate)
        {
            await gate.ConfigureAwait(false); // deliberately ignores ct: a late answer must be discarded by the caller
        }

        lock (_lock)
        {
            return TakeError() is { } error ? ApiResult<InternalAsset>.Fail(error) : Visible(id) is { } state ? ApiResult<InternalAsset>.Ok(View(state)) : NotFound();
        }
    }

    public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_lock)
        {
            if (TakeError() is { } error)
            {
                return Task.FromResult(ApiResult<InternalAsset>.Fail(error));
            }

            var state = _assets.Values.FirstOrDefault(a => a.QrToken is not null && string.Equals(a.QrToken, token, StringComparison.OrdinalIgnoreCase));
            return Task.FromResult(state is not null && Visible(state) ? ApiResult<InternalAsset>.Ok(View(state)) : NotFound());
        }
    }

    public async Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ReadGate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        lock (_lock)
        {
            if (TakeError() is { } error)
            {
                return ApiResult<AssetRecords>.Fail(error);
            }

            return Visible(id) is { } s
                ? ApiResult<AssetRecords>.Ok(new AssetRecords([.. s.Active.Values], [.. s.Changes], [.. s.History], [.. s.Inspections], false))
                : NotFound<AssetRecords>();
        }
    }

    public async Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(
        InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Gate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        lock (_lock)
        {
            ComponentChangeCalls++;
            if (TakeError() is { } error)
            {
                return ApiResult<InternalAsset>.Fail(error);
            }

            if (Validate(change) is { } invalid)
            {
                return ApiResult<InternalAsset>.Fail(invalid); // the server validates before it authorizes
            }

            var state = Visible(id);
            if (state is null)
            {
                return NotFound();
            }

            if (state.TechnicianId != Me)
            {
                return ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.Forbidden, Code: "technician_required"));
            }

            var signature = $"{id}|{etag}|{change.Signature}";
            if (_replay.TryGetValue(idempotencyKey, out var prior))
            {
                return prior.Signature == signature
                    ? ApiResult<InternalAsset>.Ok(prior.Result)
                    : ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "idempotency_mismatch"));
            }

            if (string.IsNullOrWhiteSpace(etag))
            {
                return ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.Server, Code: "precondition_required"));
            }

            if (etag != $"\"{state.Version}\"")
            {
                return ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.StaleVersion, Code: "stale_version"));
            }

            if (Apply(state, change) is { } rejection)
            {
                return ApiResult<InternalAsset>.Fail(rejection); // atomic: nothing is written on a rejection
            }

            WriteCount++;
            var updated = View(state);
            _replay[idempotencyKey] = (signature, updated);
            return ApiResult<InternalAsset>.Ok(updated);
        }
    }

    private static ApiError? Validate(ComponentChange c)
    {
        var installs = c.NewComponent is not null;
        var invalid = string.IsNullOrWhiteSpace(c.Notes) || c.Notes.Length > ComponentChangeNotes.MaxLength
            || (c.RemovedInstallationId is null && !installs)
            || (installs && (string.IsNullOrWhiteSpace(c.Slot) || c.Slot.Length > 100 || string.IsNullOrWhiteSpace(c.NewComponent!.Category)
                || c.NewComponent.Category.Length > 100 || c.NewComponent.SerialNumber?.Length > 200));
        return invalid ? new ApiError(ApiErrorKind.Validation, Code: "invalid_component_change") : null;
    }

    private ApiError? Apply(AssetState state, ComponentChange change)
    {
        Guid? removedId = null;
        if (change.RemovedInstallationId is { } installationId)
        {
            if (!state.Active.ContainsKey(installationId))
            {
                return new ApiError(ApiErrorKind.NotFound, Code: "installation_not_found");
            }

            removedId = installationId;
        }

        Guid? addedId = null;
        InstalledComponent? added = null;
        if (change.NewComponent is { } part)
        {
            var slot = change.Slot!.Trim().ToUpperInvariant();
            if (state.Active.Values.Any(c => c.Slot == slot && c.InstallationId != removedId))
            {
                return new ApiError(ApiErrorKind.Rejected, Code: "occupied_slot");
            }

            added = new InstalledComponent(Guid.NewGuid(), Guid.NewGuid(), part.Category, part.SerialNumber, slot, Me, DateTimeOffset.UtcNow);
            addedId = added.InstallationId;
        }

        if (removedId is { } gone)
        {
            state.Active.Remove(gone);
        }

        if (added is not null)
        {
            state.Active[added.InstallationId] = added;
        }

        state.Version++;
        var change0 = new ComponentChangeRecord(++_eventId, DateTimeOffset.UtcNow, Me, removedId, addedId, change.Notes);
        state.Changes.Add(change0);
        state.History.Add(new AssetHistoryEntry(++_eventId, change0.At, Me, "component_change", null, null, $"component_change:{change0.Id}", state.Version));
        return null;
    }

    private bool Visible(AssetState s) => s.TechnicianId == Me || s.CustodianId == Me;

    private AssetState? Visible(InternalAssetId id) => _assets.TryGetValue(id.Value, out var s) && Visible(s) ? s : null;

    private static InternalAsset View(AssetState s) => new(
        new InternalAssetId(s.Id), s.ServiceTag, s.Description, s.Specifications, "Observed functional", "Demo office",
        s.CustodianId, s.TechnicianId, s.Version, s.CreatedAt, $"\"{s.Version}\"");

    private static ApiResult<InternalAsset> NotFound() => NotFound<InternalAsset>();

    private static ApiResult<T> NotFound<T>() => ApiResult<T>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));

    private ApiError? TakeError()
    {
        var error = NextError;
        NextError = null;
        return error;
    }

    private AssetState Seed(InternalAssetId id, string tag, string description, string specs, Guid? custodian, Guid? technician)
    {
        var state = new AssetState(id.Value, tag, description, specs, custodian, technician, id == LaptopId ? LaptopQrToken : null);
        _assets[id.Value] = state;
        return state;
    }

    private sealed class AssetState(Guid id, string tag, string description, string specs, Guid? custodian, Guid? technician, string? qr)
    {
        public Guid Id { get; } = id;

        public string ServiceTag { get; } = tag;

        public string Description { get; } = description;

        public string Specifications { get; } = specs;

        public Guid? CustodianId { get; } = custodian;

        public Guid? TechnicianId { get; } = technician;

        public string? QrToken { get; } = qr;

        public long Version { get; set; } = 1;

        public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow.AddDays(-90);

        public Dictionary<Guid, InstalledComponent> Active { get; } = [];

        public List<ComponentChangeRecord> Changes { get; } = [];

        public List<AssetHistoryEntry> History { get; } = [];

        public List<InspectionEntry> Inspections { get; } = [];

        public void Install(string slot, string category, string serial, Guid by)
        {
            var part = new InstalledComponent(Guid.NewGuid(), Guid.NewGuid(), category, serial, slot, by, DateTimeOffset.UtcNow.AddDays(-90));
            Active[part.InstallationId] = part;
        }
    }
}
