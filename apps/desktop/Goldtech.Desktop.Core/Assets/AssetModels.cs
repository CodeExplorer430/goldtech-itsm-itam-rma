// Shapes of the PUBLISHED asset contract (docs/api/asset-registry.md, asset-technical.md; pinned in
// Goldtech.Desktop.Core.Tests/Contract/openapi-383d2df.json). Nothing here is a client invention: every field is a server field,
// and the only derived values are display labels. The development candidate is still unreviewed/unapproved upstream.
namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Key of a Goldtech-owned internal asset. Deliberately a distinct type: a customer product or RMA case identifier (ADR-0003)
/// can never be passed where an internal asset is expected. The server decides what an id denotes.
/// </summary>
public readonly record struct InternalAssetId
{
    public InternalAssetId(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("An asset id cannot be empty.", nameof(value));
        }

        Value = value;
    }

    public Guid Value { get; }

    public override string ToString() => Value.ToString("D");
}

/// <summary>
/// An internal asset as the server reports it, with the quoted ETag to send as <c>If-Match</c> on the next write. The AssetAdmin-only
/// QR token is deliberately not modelled: the technician client never needs it and must not keep it.
/// </summary>
public sealed record InternalAsset(
    InternalAssetId Id,
    string ServiceTag,
    string Description,
    string Specifications,
    string Condition,
    string Location,
    Guid? CustodianId,
    Guid? TechnicianId,
    long Version,
    DateTimeOffset CreatedAt,
    string ETag)
{
    public string Title => $"{ServiceTag} · {Description}";

    public string Custodian => CustodianId is { } id ? ShortId(id) : "none";

    public string AssignedTechnician => TechnicianId is { } id ? ShortId(id) : "none";

    internal static string ShortId(Guid id) => id.ToString("N")[..8];
}

/// <summary>One row of the scoped asset list, with whether the signed-in user is the assigned technician (a UI hint only).</summary>
public sealed record AssetListItem(InternalAsset Asset, bool IsAssignedToYou)
{
    public string Access => IsAssignedToYou ? "Assigned to you" : "Read-only (not assigned to you)";
}

/// <summary>One page of <c>GET /assets</c>. The cursor is the server-issued UUID of the last row.</summary>
public sealed record AssetListPage(IReadOnlyList<InternalAsset> Items, Guid? NextCursor);

/// <summary>An active installation of a component in the asset. <see cref="InstallationId"/> is what a removal names.</summary>
public sealed record InstalledComponent(
    Guid InstallationId, Guid ComponentId, string Category, string? SerialNumber, string Slot, Guid InstalledBy, DateTimeOffset InstalledAt)
{
    public string SerialLabel => string.IsNullOrWhiteSpace(SerialNumber) ? "no serial recorded" : SerialNumber;

    public string Display => $"{Slot}: {Category} · {SerialLabel}";
}

public enum ComponentChangeKind { Unknown, Installation, Removal, Replacement }

/// <summary>Immutable, server-attributed component change. It references installations by id; the readable description is its notes.</summary>
public sealed record ComponentChangeRecord(
    long Id, DateTimeOffset At, Guid ActorId, Guid? RemovedInstallationId, Guid? InstalledInstallationId, string Notes)
{
    /// <summary>Derived only from which installation ids are present; no other meaning is inferred.</summary>
    public ComponentChangeKind Kind => (RemovedInstallationId.HasValue, InstalledInstallationId.HasValue) switch
    {
        (true, true) => ComponentChangeKind.Replacement,
        (true, false) => ComponentChangeKind.Removal,
        (false, true) => ComponentChangeKind.Installation,
        _ => ComponentChangeKind.Unknown,
    };

    public string Actor => InternalAsset.ShortId(ActorId);
}

/// <summary>Immutable asset event (registration, custody, assignment, inspection and component-change markers).</summary>
public sealed record AssetHistoryEntry(
    long Id, DateTimeOffset At, Guid ActorId, string Action, Guid? PreviousUserId, Guid? NewUserId, string? Note, long Version)
{
    public string Actor => InternalAsset.ShortId(ActorId);
}

/// <summary>Observation recorded in the field app (Flutter owns writing it); read-only in WPF.</summary>
public sealed record InspectionEntry(long Id, DateTimeOffset At, Guid ActorId, string Observation, string ConditionObserved)
{
    public string Actor => InternalAsset.ShortId(ActorId);
}

/// <summary>
/// The lists shown beside an asset, each read oldest-first by the server and capped by a constant page bound.
/// <see cref="Truncated"/> is true when any list stopped at the bound, so the screen never claims completeness it does not have.
/// </summary>
public sealed record AssetRecords(
    IReadOnlyList<InstalledComponent> Components,
    IReadOnlyList<ComponentChangeRecord> Changes,
    IReadOnlyList<AssetHistoryEntry> History,
    IReadOnlyList<InspectionEntry> Inspections,
    bool Truncated);
