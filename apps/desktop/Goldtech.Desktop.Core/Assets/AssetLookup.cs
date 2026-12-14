using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Finds an asset by service tag. The contract has no search route, so this pages the caller's own scoped list a bounded number
/// of times and matches the tag on the client. A match is only a way to pick an id: the asset is then read afresh with
/// <c>GET /assets/{id}</c>, because a list row carries no ETag header (the adapter synthesises one from the body) and the next
/// write must start from the server's own.
/// </summary>
public static class AssetLookup
{
    public const int PageSize = 100;

    public const int MaxPages = 20;

    /// <summary>Stable problem code: the whole accessible list was read and no row had the tag.</summary>
    public const string NotFoundCode = "tag_not_found";

    /// <summary>Stable problem code: the page bound was reached before the list ended, so absence is unproven.</summary>
    public const string IncompleteCode = "lookup_incomplete";

    public static async Task<ApiResult<InternalAsset>> FindByTagAsync(IAssetRepairApi api, string serviceTag, CancellationToken ct)
    {
        var wanted = serviceTag.Trim();
        Guid? after = null;
        var seenCursors = new HashSet<Guid>();
        for (var page = 0; page < MaxPages; page++)
        {
            var result = await api.ListAssetsAsync(after, PageSize, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested(); // cancelled while paging (reset or expired session): send nothing more
            if (!result.IsSuccess)
            {
                return ApiResult<InternalAsset>.Fail(result.Error!);
            }

            var match = result.Value!.Items.FirstOrDefault(a => string.Equals(a.ServiceTag, wanted, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return await api.GetAssetAsync(match.Id, ct).ConfigureAwait(false);
            }

            if (result.Value.NextCursor is not { } next)
            {
                return ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.NotFound, Code: NotFoundCode));
            }

            if (!seenCursors.Add(next))
            {
                return ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.Server, Code: "invalid_response"));
            }

            after = next;
        }

        return ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.NotFound, Code: IncompleteCode));
    }
}
