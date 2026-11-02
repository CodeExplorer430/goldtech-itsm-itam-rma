using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// PROPOSED (issue #8), not published. Port to the internal asset repair API that the WPF technician workbench needs.
/// No HTTP adapter exists: the routes are not in docs/api/openapi-v1.json, so the only implementation is the explicit
/// demo adapter. Every member takes an <see cref="InternalAssetKey"/> or a repair id, never a customer product identifier.
/// The client never registers assets, issues tags, transfers custody or holds stock.
/// </summary>
public interface IAssetRepairApi
{
    /// <summary>Hardware work on the caller's tickets that names an internal asset.</summary>
    Task<ApiResult<IReadOnlyList<RepairWorkItem>>> ListRepairWorkAsync(CancellationToken ct);

    /// <summary>Read-only identity, installed components and append-only histories of one internal asset.</summary>
    Task<ApiResult<InternalAssetDetail>> GetAssetAsync(InternalAssetKey asset, CancellationToken ct);

    /// <summary>Returns the open repair record for this ticket and asset, creating it if none exists.</summary>
    Task<ApiResult<RepairRecord>> OpenRepairAsync(Guid ticketId, InternalAssetKey asset, string idempotencyKey, CancellationToken ct);

    Task<ApiResult<RepairRecord>> GetRepairAsync(Guid repairId, CancellationToken ct);

    /// <summary>Records one removal plus installation atomically. Sends the repair's quoted ETag as If-Match.</summary>
    Task<ApiResult<RepairRecord>> RecordComponentChangeAsync(Guid repairId, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct);
}
