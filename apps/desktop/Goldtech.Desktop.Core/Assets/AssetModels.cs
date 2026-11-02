// PROPOSED (issue #8), not published. These shapes are the client's request to the backend owner; they are not in
// docs/api/openapi-v1.json. Only the demo adapter implements them. Replace with the published contract when it exists.
namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Key of a Goldtech-owned internal asset (service tag issued by Web). Deliberately a distinct type: a customer product
/// identifier (RMA, ADR-0003) can never be passed where an internal asset is expected. Whether a tag really denotes an
/// internal asset is decided by the server.
/// </summary>
public readonly record struct InternalAssetKey
{
    public InternalAssetKey(string serviceTag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceTag);
        ServiceTag = serviceTag.Trim();
    }

    public string ServiceTag { get; }

    public override string ToString() => ServiceTag;
}

/// <summary>Read-only identity of an internal asset. Assigned user and location are the server's authorized labels.</summary>
public sealed record InternalAsset(InternalAssetKey Key, string Description, string Specifications, string AssignedUserLabel, string Location);

/// <summary>A part currently installed in the asset, as the server reports it.</summary>
public sealed record InstalledComponent(string Slot, string Category, string Serial)
{
    public string Display => $"{Slot}: {Category} {Serial}";
}

/// <summary>Append-only, server-attributed component history entry (removal, installation or replacement).</summary>
public sealed record ComponentHistoryEntry(
    long Id, DateTimeOffset At, Guid ActorId, string Operation, string Slot, string? RemovedSerial, string? InstalledSerial, Guid? RepairId)
{
    public string Actor => ActorId.ToString("N")[..8];
}

/// <summary>Append-only, server-attributed maintenance entry.</summary>
public sealed record MaintenanceEntry(long Id, DateTimeOffset At, Guid ActorId, string Summary)
{
    public string Actor => ActorId.ToString("N")[..8];
}

public enum RepairStatus { Unknown, Open, Completed }

/// <summary>Repair record linked to one ticket and one internal asset by explicit type and key.</summary>
public sealed record RepairRecord(Guid Id, Guid TicketId, InternalAssetKey Asset, RepairStatus Status, long Version, string ETag)
{
    public string ShortId => Id.ToString("N")[..8];
}

/// <summary>Everything the read-only asset panel shows, read consistently by the adapter.</summary>
public sealed record InternalAssetDetail(
    InternalAsset Asset,
    IReadOnlyList<InstalledComponent> Components,
    IReadOnlyList<ComponentHistoryEntry> ComponentHistory,
    IReadOnlyList<MaintenanceEntry> MaintenanceHistory,
    IReadOnlyList<RepairRecord> Repairs);

/// <summary>Hardware work on one of the technician's tickets that names an internal asset. Entry point for a repair.</summary>
public sealed record RepairWorkItem(Guid TicketId, string TicketTitle, InternalAssetKey Asset)
{
    public string TicketShortId => TicketId.ToString("N")[..8];
}

public sealed record RemovedPart(string Category, string Serial, string Condition);

public sealed record InstalledPart(string Category, string Serial);

public enum VerificationResult { NotRecorded, Passed, Failed }

/// <summary>A post-installation check the technician performed: a fact they entered, never inferred by the client.</summary>
public sealed record VerificationFact(string Check, VerificationResult Result, string Evidence);

/// <summary>
/// One component change, submitted atomically: the removal and the installation are recorded together or not at all.
/// The server validates part uniqueness, ownership and repair state.
/// </summary>
public sealed record ComponentChange(
    RemovedPart Removed, InstalledPart Installed, string Slot, string Notes, IReadOnlyList<VerificationFact> Verification)
{
    /// <summary>Stable text used to decide whether a retry is the same logical submission (idempotency key reuse).</summary>
    public string Signature =>
        string.Join("\n", Removed.Category, Removed.Serial, Removed.Condition, Installed.Category, Installed.Serial, Slot, Notes,
            string.Join("\n", Verification.Select(v => $"{v.Check}|{v.Result}|{v.Evidence}")));
}
