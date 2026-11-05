using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Scripted port for paging and failure paths the demo adapter does not model.</summary>
internal sealed class ScriptedAssetApi : IAssetRepairApi
{
    public const string Tag = "GT-AST-000777";

    public bool PagesForever { get; init; }

    public bool Empty { get; init; }

    public int MatchOnPage { get; init; } = 1;

    public int PageLimit { get; init; } = int.MaxValue;

    public ApiError? RecordsError { get; init; }

    public ApiError? GetError { get; init; }

    /// <summary>ETag of <c>GET /assets/{id}</c>. Deliberately different from the list rows' ETag ("1").</summary>
    public const string GetETag = "\"7\"";

    public int ListCalls { get; private set; }

    /// <summary>Ids read with <c>GetAssetAsync</c>, in order.</summary>
    public List<InternalAssetId> GetCalls { get; } = [];

    public InternalAssetId? MatchedListId { get; private set; }

    public string? MatchedListETag { get; private set; }

    public List<Guid?> CursorsSeen { get; } = [];

    public List<Guid> IssuedCursors { get; } = [];

    public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? after, int limit, CancellationToken ct)
    {
        ListCalls++;
        CursorsSeen.Add(after);
        if (Empty)
        {
            return Task.FromResult(ApiResult<AssetListPage>.Ok(new AssetListPage([], null)));
        }

        var item = Make(ListCalls == MatchOnPage ? Tag : $"GT-AST-{ListCalls:D6}", ListCalls);
        if (ListCalls == MatchOnPage)
        {
            MatchedListId = item.Id;
            MatchedListETag = item.ETag;
        }

        var more = PagesForever || ListCalls < Math.Min(MatchOnPage, PageLimit);
        Guid? cursor = more ? Guid.NewGuid() : null;
        if (cursor is { } issued)
        {
            IssuedCursors.Add(issued);
        }

        return Task.FromResult(ApiResult<AssetListPage>.Ok(new AssetListPage([item], cursor)));
    }

    public Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct)
    {
        GetCalls.Add(id);
        return Task.FromResult(GetError is { } error ? ApiResult<InternalAsset>.Fail(error) : ApiResult<InternalAsset>.Ok(Make(Tag, 1) with { Id = id, Version = 7, ETag = GetETag }));
    }

    public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct) =>
        Task.FromResult(ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found")));

    public Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct) =>
        Task.FromResult(RecordsError is { } error ? ApiResult<AssetRecords>.Fail(error) : ApiResult<AssetRecords>.Ok(new AssetRecords([], [], [], [], false)));

    public Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct) =>
        throw new NotSupportedException("The scripted port is read-only.");

    private static InternalAsset Make(string tag, int n) => new(
        new InternalAssetId(new Guid(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), tag, "Synthetic", "spec", "Observed functional", "Lab",
        null, DemoTicketApi.TechnicianId, 1, DateTimeOffset.UnixEpoch, "\"1\"");
}
