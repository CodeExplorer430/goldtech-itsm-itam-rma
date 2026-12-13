using System.Globalization;
using System.Text.Json;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Production adapter for the published product-service contract (<c>docs/api/product-service.md</c>, base
/// <c>/api/v1/product-service-cases</c>). It adds no authentication: the shared HttpClient pipeline attaches the bearer token.
/// Bodies are never put into errors; the server's stable error code and correlation id are the only details carried.
/// </summary>
public sealed class HttpRmaAssessmentApi(HttpClient http) : IRmaAssessmentApi
{
    public const int PageSize = 100;
    public const int MaxCasePages = 10;
    public const int MaxHistoryPages = 20;

    private const string Base = "api/v1/product-service-cases";

    private sealed record CaseBody(
        Guid Id, long Number, Guid ProductId, Guid IntakeBy, DateTimeOffset ReceivedAt, Guid? TechnicianId, string? Status,
        string? ReportedIssue, string? IntakeCondition, string? Findings, string? Disposition, string? Evidence, long Version,
        bool AssessmentReconfirmationRequired = false);

    private sealed record ProductBody(Guid Id, string? CustomerReference, string? Model, string? SerialNumber);

    private sealed record RmaBody(Guid Id, Guid CaseId, string? Reference, DateTimeOffset? ReleasedAt);

    private sealed record CaseDto(CaseBody? Case, ProductBody? Product, RmaBody? Rma);

    private sealed record CasePageDto(List<CaseDto>? Items, long? NextCursor);

    private sealed record EventDto(long Id, Guid ActorId, string? Action, string? Status, string? Detail, DateTimeOffset At);

    private sealed record HistoryPageDto(List<EventDto>? Items, long? NextCursor);

    private sealed record ReportDto(CaseDto? Record, bool? IsDraft);

    public async Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct)
    {
        var all = new List<RmaCase>();
        long after = 0;
        for (var page = 0; page < MaxCasePages; page++)
        {
            var path = $"{Base}?limit={PageSize}" + (after == 0 ? string.Empty : $"&after={Cursor(after)}");
            var result = await ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, path), ReadCasePage, ct).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return ApiResult<RmaCaseList>.Fail(result.Error!);
            }

            all.AddRange(result.Value!.Cases);
            if (result.Value.Next is not { } next)
            {
                return ApiResult<RmaCaseList>.Ok(new RmaCaseList(all, false));
            }

            if (next <= after)
            {
                return ApiResult<RmaCaseList>.Fail(new ApiError(ApiErrorKind.Server, Code: "invalid_response"));
            }

            after = next;
        }

        return ApiResult<RmaCaseList>.Ok(new RmaCaseList(all, true));
    }

    public Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct) =>
        ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, $"{Base}/{caseId}"), ReadCase, ct);

    public async Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct)
    {
        var all = new List<ServiceHistoryEntry>();
        long after = 0;
        for (var page = 0; page < MaxHistoryPages; page++)
        {
            var path = $"{Base}/{caseId}/history?limit={PageSize}" + (after == 0 ? string.Empty : $"&after={Cursor(after)}");
            var result = await ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, path), ReadHistoryPage, ct).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return ApiResult<ServiceHistory>.Fail(result.Error!);
            }

            all.AddRange(result.Value!.Entries);
            if (result.Value.Next is not { } next)
            {
                return ApiResult<ServiceHistory>.Ok(new ServiceHistory(all, false));
            }

            if (next <= after)
            {
                return ApiResult<ServiceHistory>.Fail(new ApiError(ApiErrorKind.Server, Code: "invalid_response"));
            }

            after = next;
        }

        return ApiResult<ServiceHistory>.Ok(new ServiceHistory(all, true));
    }

    public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) =>
        ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Get, $"{Base}/{caseId}/report"),
            async (response, token) =>
            {
                var dto = await ApiCall.ReadJsonAsync<ReportDto>(response, token).ConfigureAwait(false);
                return new RmaReportData(ToCase(dto.Record, null), dto.IsDraft ?? throw new JsonException("missing isDraft"));
            },
            ct);

    public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct) =>
        Command(caseId, "start", new { }, etag, idempotencyKey, ct);

    public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string idempotencyKey, CancellationToken ct) =>
        Command(caseId, "assessment", new { findings = assessment.Findings, disposition = assessment.Disposition, evidence = assessment.Evidence }, etag, idempotencyKey, ct);

    public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct) =>
        Command(caseId, "complete", new { }, etag, idempotencyKey, ct);

    private Task<ApiResult<RmaCase>> Command(Guid caseId, string operation, object body, string etag, string key, CancellationToken ct) =>
        ApiCall.SendAsync(http, ApiCall.Post($"{Base}/{caseId}/{operation}", body, etag, key), ReadCase, ct);

    private static string Cursor(long value) => Uri.EscapeDataString(value.ToString(CultureInfo.InvariantCulture));

    private static async Task<RmaCase> ReadCase(HttpResponseMessage response, CancellationToken ct) =>
        ToCase(await ApiCall.ReadJsonAsync<CaseDto>(response, ct).ConfigureAwait(false), ApiCall.ETagOf(response));

    private static async Task<(List<RmaCase> Cases, long? Next)> ReadCasePage(HttpResponseMessage response, CancellationToken ct)
    {
        var dto = await ApiCall.ReadJsonAsync<CasePageDto>(response, ct).ConfigureAwait(false);
        return ([.. ApiCall.NoNulls(dto.Items ?? throw new JsonException("missing items")).Select(i => ToCase(i, null))], dto.NextCursor);
    }

    private static async Task<(List<ServiceHistoryEntry> Entries, long? Next)> ReadHistoryPage(HttpResponseMessage response, CancellationToken ct)
    {
        var dto = await ApiCall.ReadJsonAsync<HistoryPageDto>(response, ct).ConfigureAwait(false);
        var entries = ApiCall.NoNulls(dto.Items ?? throw new JsonException("missing items")).Select(ToEntry);
        return ([.. entries], dto.NextCursor);
    }

    private static ServiceHistoryEntry ToEntry(EventDto e)
    {
        if (e.Id <= 0 || e.ActorId == Guid.Empty || e.At == default)
        {
            throw new JsonException("incomplete event");
        }

        var action = e.Action ?? string.Empty;
        return new ServiceHistoryEntry(e.Id, e.ActorId, action, e.Status ?? string.Empty, HistoryPresentation.Summarize(action, e.Detail), e.At);
    }

    /// <summary>Maps the wire shape; a missing section is a malformed response (reported as invalid_response by the caller).</summary>
    private static RmaCase ToCase(CaseDto? dto, string? etag)
    {
        if (dto?.Case is not { } c || dto.Product is not { } p || dto.Rma is not { } r)
        {
            throw new JsonException("incomplete case");
        }

        if (c.Id == Guid.Empty || c.Version < 1)
        {
            throw new JsonException("invalid case identity");
        }

        return new RmaCase(
            c.Id,
            c.Number,
            r.Reference ?? string.Empty,
            c.IntakeBy,
            c.ReceivedAt,
            c.TechnicianId,
            RmaPresentation.ParseStage(c.Status),
            c.ReportedIssue ?? string.Empty,
            c.IntakeCondition ?? string.Empty,
            c.Findings ?? string.Empty,
            c.Disposition ?? string.Empty,
            c.Evidence ?? string.Empty,
            new CustomerProduct(p.Id, p.CustomerReference ?? string.Empty, p.Model ?? string.Empty, p.SerialNumber ?? string.Empty),
            r.ReleasedAt,
            c.Version,
            etag ?? $"\"{c.Version.ToString(CultureInfo.InvariantCulture)}\"",
            c.AssessmentReconfirmationRequired);
    }
}
