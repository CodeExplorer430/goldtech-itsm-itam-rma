using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Port to the PUBLISHED internal asset API (docs/api/asset-registry.md and asset-technical.md). The unit of work is the asset
/// itself: there is no repair record or ticket link in the contract, so a component change is a write against the asset
/// guarded by the asset's ETag. The server alone decides who may read or write; the client never registers assets, issues
/// tags, transfers custody, assigns technicians, records inspections or holds stock.
/// </summary>
public interface IAssetRepairApi
{
    /// <summary>One page of the caller's scoped asset list (<c>GET /assets</c>); a technician sees assigned and custody assets only.</summary>
    Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? after, int limit, CancellationToken ct);

    /// <summary>Reads one asset and the ETag to use for the next write (<c>GET /assets/{id}</c>).</summary>
    Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct);

    /// <summary>Resolves a scanned QR token (<c>GET /assets/qr/{token}</c>). The token is never logged or echoed.</summary>
    Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct);

    /// <summary>Installed components, component changes, asset history and inspections, each read with bounded paging.</summary>
    Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct);

    /// <summary>
    /// Records one removal and/or installation atomically. <paramref name="etag"/> is the asset's quoted ETag (sent as
    /// <c>If-Match</c>); the result is the updated asset with its new ETag.
    /// </summary>
    Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(
        InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct);
}
