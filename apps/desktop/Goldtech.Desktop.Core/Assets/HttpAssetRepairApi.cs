using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Production adapter for the published asset contract (asset-registry.md, asset-technical.md). It never sets credentials (the
/// shared <see cref="HttpClient"/> and its bearer handler do), never logs, and never puts request or response content into an
/// error: failures carry only a status-derived kind and the server's stable problem code. Paging is bounded by constants.
/// </summary>
public sealed class HttpAssetRepairApi(HttpClient http) : IAssetRepairApi
{
    /// <summary>Rows requested per page for the record lists (server maximum is 100).</summary>
    public const int RecordPageSize = 100;

    /// <summary>Pages read per record list before the list is reported as truncated.</summary>
    public const int MaxRecordPages = 20;

    private sealed record AssetDto(
        Guid Id, string ServiceTag, string Description, string Specifications, string Condition, string Location,
        Guid? CustodianId, Guid? TechnicianId, long Version, DateTimeOffset CreatedAt);

    private sealed record AssetPageDto(List<AssetDto> Items, Guid? NextCursor);

    private sealed record ComponentDto(
        Guid InstallationId, Guid ComponentId, string Category, string? SerialNumber, string Slot, Guid InstalledBy, DateTimeOffset InstalledAt);

    private sealed record ChangeDto(long Id, Guid AssetId, Guid ActorId, Guid? RemovedInstallationId, Guid? InstalledInstallationId, string Notes, DateTimeOffset At);

    private sealed record HistoryDto(long Id, Guid AssetId, Guid ActorId, string Action, Guid? PreviousUserId, Guid? NewUserId, string? Note, long Version, DateTimeOffset At);

    private sealed record InspectionDto(long Id, Guid AssetId, Guid ActorId, string Observation, string ConditionObserved, DateTimeOffset At);

    private sealed record PageDto<TItem, TCursor>(List<TItem> Items, TCursor? NextCursor)
        where TCursor : struct;

    private sealed record Collected<T>(List<T> Items, bool Truncated);

    private sealed record NewComponentBody(string Category, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SerialNumber);

    private sealed record ChangeBody(
        string Notes,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? RemovedInstallationId,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? InstalledComponentId,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NewComponentBody? NewComponent,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Slot);

    /// <summary>True for the 64-hexadecimal-character QR token format the registry issues. Used to route a scanned code.</summary>
    public static bool IsQrToken(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);

    public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? after, int limit, CancellationToken ct)
    {
        var path = $"api/v1/assets?limit={limit.ToString(CultureInfo.InvariantCulture)}" + (after is { } cursor ? $"&after={Uri.EscapeDataString(cursor.ToString("D"))}" : string.Empty);
        return ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Get, path),
            async (response, token) =>
            {
                var page = await ApiCall.ReadStrictAsync<AssetPageDto>(response, token).ConfigureAwait(false);
                return new AssetListPage([.. ApiCall.NoNulls(page.Items).Select(i => ToAsset(i, null))], page.NextCursor);
            },
            ct);
    }

    public Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct) =>
        ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, $"api/v1/assets/{id}"), ReadAsset, ct);

    public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct) =>
        IsQrToken(token)
            ? ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, $"api/v1/assets/qr/{Uri.EscapeDataString(token)}"), ReadAsset, ct)
            : Task.FromResult(ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"))); // the server answers 404 for a malformed token too

    public async Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct)
    {
        var root = $"api/v1/assets/{id}";
        var components = await CollectAsync<ComponentDto, Guid>($"{root}/components", ct).ConfigureAwait(false);
        if (!components.IsSuccess)
        {
            return ApiResult<AssetRecords>.Fail(components.Error!);
        }

        var changes = await CollectAsync<ChangeDto, long>($"{root}/component-changes", ct).ConfigureAwait(false);
        if (!changes.IsSuccess)
        {
            return ApiResult<AssetRecords>.Fail(changes.Error!);
        }

        var history = await CollectAsync<HistoryDto, long>($"{root}/history", ct).ConfigureAwait(false);
        if (!history.IsSuccess)
        {
            return ApiResult<AssetRecords>.Fail(history.Error!);
        }

        var inspections = await CollectAsync<InspectionDto, long>($"{root}/inspections", ct).ConfigureAwait(false);
        if (!inspections.IsSuccess)
        {
            return ApiResult<AssetRecords>.Fail(inspections.Error!);
        }

        return ApiResult<AssetRecords>.Ok(new AssetRecords(
            [.. components.Value!.Items.Select(c => new InstalledComponent(c.InstallationId, c.ComponentId, c.Category, c.SerialNumber, c.Slot, c.InstalledBy, c.InstalledAt))],
            [.. changes.Value!.Items.Select(c => new ComponentChangeRecord(c.Id, c.At, c.ActorId, c.RemovedInstallationId, c.InstalledInstallationId, c.Notes))],
            [.. history.Value!.Items.Select(h => new AssetHistoryEntry(h.Id, h.At, h.ActorId, h.Action, h.PreviousUserId, h.NewUserId, h.Note, h.Version))],
            [.. inspections.Value!.Items.Select(i => new InspectionEntry(i.Id, i.At, i.ActorId, i.Observation, i.ConditionObserved))],
            components.Value.Truncated || changes.Value.Truncated || history.Value.Truncated || inspections.Value.Truncated));
    }

    public Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(
        InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct)
    {
        var body = new ChangeBody(
            change.Notes,
            change.RemovedInstallationId,
            change.InstalledComponentId,
            change.NewComponent is { } part ? new NewComponentBody(part.Category, part.SerialNumber) : null,
            change.Slot);
        return ApiCall.SendAsync(http, ApiCall.Post($"api/v1/assets/{id}/component-changes", body, etag, idempotencyKey), ReadAsset, ct);
    }

    private async Task<ApiResult<Collected<TItem>>> CollectAsync<TItem, TCursor>(string path, CancellationToken ct)
        where TCursor : struct
    {
        var all = new List<TItem>();
        TCursor? after = null;
        var seenCursors = new HashSet<TCursor>();
        for (var page = 0; page < MaxRecordPages; page++)
        {
            var url = $"{path}?limit={RecordPageSize.ToString(CultureInfo.InvariantCulture)}"
                + (after is { } cursor ? $"&after={Uri.EscapeDataString(string.Create(CultureInfo.InvariantCulture, $"{cursor}"))}" : string.Empty);
            var result = await ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, url), ApiCall.ReadStrictAsync<PageDto<TItem, TCursor>>, ct).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return ApiResult<Collected<TItem>>.Fail(result.Error!);
            }

            if (result.Value!.Items.Exists(i => i is null))
            {
                return ApiResult<Collected<TItem>>.Fail(new ApiError(ApiErrorKind.Server, Code: "invalid_response"));
            }

            all.AddRange(result.Value.Items);
            if (result.Value.NextCursor is not { } next)
            {
                return ApiResult<Collected<TItem>>.Ok(new Collected<TItem>(all, false));
            }

            if (!seenCursors.Add(next) || (after is long prevId && next is long nextId && nextId <= prevId))
            {
                return ApiResult<Collected<TItem>>.Fail(new ApiError(ApiErrorKind.Server, Code: "invalid_response"));
            }

            after = next;
        }

        return ApiResult<Collected<TItem>>.Ok(new Collected<TItem>(all, true));
    }

    private static async Task<InternalAsset> ReadAsset(HttpResponseMessage response, CancellationToken ct) =>
        ToAsset(await ApiCall.ReadStrictAsync<AssetDto>(response, ct).ConfigureAwait(false), ApiCall.ETagOf(response));

    private static InternalAsset ToAsset(AssetDto d, string? etag) => new(
        d.Id == Guid.Empty ? throw new JsonException("empty asset id") : new InternalAssetId(d.Id), d.ServiceTag, d.Description, d.Specifications, d.Condition, d.Location,
        d.CustodianId, d.TechnicianId, d.Version, d.CreatedAt, etag ?? $"\"{d.Version}\"");
}
