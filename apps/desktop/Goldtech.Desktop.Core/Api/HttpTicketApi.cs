using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

/// <summary>Production adapter for the reviewed /api/v1 ticket contract (docs/api/openapi-v1.json).</summary>
public sealed class HttpTicketApi(HttpClient http) : ITicketApi
{
    private const int MaxHistoryPages = 50;

    private sealed record TicketDto(
        Guid Id, Guid RequesterId, Guid ReportedBy, Guid? TechnicianId, string Title, string Description, string SourceChannel,
        string Status, long Version, string? Findings, int WorkCycle, Guid? VerifiedDiagnosisId, DateTimeOffset CreatedAt,
        string? EquipmentReference = null, string? Location = null, string? Department = null, string? PendingReason = null, string? PendingNote = null);

    private sealed record TicketPageDto(List<TicketDto> Items, string? NextCursor);

    private sealed record UnassignedTicketDto(
        Guid Id, string Title, string SourceChannel, string Status, DateTimeOffset CreatedAt, long Version,
        string? EquipmentReference = null, string? Location = null, string? Department = null);

    private sealed record UnassignedTicketPageDto(List<UnassignedTicketDto> Items, string? NextCursor);

    private sealed record HistoryPageDto(List<HistoryEntry> Items, long? NextCursor);

    private sealed record DraftOriginPageDto(List<AcceptedDraftOriginRecord> Items, Guid? NextCursor);

    public async Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct)
    {
        var path = $"api/v1/tickets?limit={limit}" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
        return await ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Get, path),
            async (response, token) =>
            {
                var dto = await ApiCall.ReadStrictAsync<TicketPageDto>(response, token).ConfigureAwait(false);
                return new TicketPage([.. ApiCall.NoNulls(dto.Items).Select(i => ToTicket(i, null))], dto.NextCursor);
            },
            ct).ConfigureAwait(false);
    }

    public async Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct)
    {
        var path = $"api/v1/tickets/unassigned?limit={limit}" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
        return await ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Get, path),
            async (response, token) =>
            {
                var dto = await ApiCall.ReadStrictAsync<UnassignedTicketPageDto>(response, token).ConfigureAwait(false);
                return new UnassignedTicketPage([.. ApiCall.NoNulls(dto.Items).Select(ToUnassigned)], dto.NextCursor);
            },
            ct).ConfigureAwait(false);
    }

    public async Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct)
    {
        var ticket = await ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, $"api/v1/tickets/{id}"), ReadTicket, ct).ConfigureAwait(false);
        if (!ticket.IsSuccess)
        {
            return ApiResult<TicketDetail>.Fail(ticket.Error!);
        }

        var history = await ReadHistoryAsync(id, ct).ConfigureAwait(false);
        if (!history.IsSuccess)
        {
            return ApiResult<TicketDetail>.Fail(history.Error!);
        }

        var diagnosis = await ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Get, $"api/v1/tickets/{id}/diagnosis"),
            async (response, token) => ApiCall.IsNoContent(response) ? null : await ApiCall.ReadStrictAsync<Diagnosis>(response, token).ConfigureAwait(false),
            ct).ConfigureAwait(false);
        // A requester-only viewer may read the ticket but not its technical record. Any other refusal still fails the load.
        var withheld = diagnosis.Error is { Kind: ApiErrorKind.Forbidden, Code: "technical_history_forbidden" };
        return diagnosis.IsSuccess || withheld
            ? ApiResult<TicketDetail>.Ok(new TicketDetail(ticket.Value!, diagnosis.Value, history.Value!, withheld))
            : ApiResult<TicketDetail>.Fail(diagnosis.Error!);
    }

    public Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string idempotencyKey, string? note, CancellationToken ct) =>
        Command(id, "claim", new { note }, etag, idempotencyKey, ct);

    public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string idempotencyKey, CancellationToken ct) =>
        Command(id, "start", new { }, etag, idempotencyKey, ct);

    public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct, DraftOrigin? origin = null) =>
        Command(
            id,
            "worklogs",
            origin is null ? new { text } : new { text, draftOrigin = new { sourceText = origin.SourceText, reviewAccepted = origin.ReviewAccepted } },
            etag,
            idempotencyKey,
            ct);

    public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct) =>
        Command(id, "findings", new { text }, etag, idempotencyKey, ct);

    public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string idempotencyKey, string? pendingReason, string? pendingNote, CancellationToken ct) =>
        Command(id, "pending", new { pendingReason, pendingNote }, etag, idempotencyKey, ct);

    public Task<ApiResult<Ticket>> SaveDiagnosisAsync(
        Guid id, string diagnosis, string evidence, string etag, string idempotencyKey, CancellationToken ct,
        string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved) =>
        Command(id, "diagnosis", new { diagnosis, evidence, causeStatus, outcomeStatus }, etag, idempotencyKey, ct);

    public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string resolutionText, string etag, string idempotencyKey, CancellationToken ct) =>
        Command(id, "resolve", new { text = resolutionText }, etag, idempotencyKey, ct);

    public async Task<ApiResult<DraftOriginPage>> GetDraftOriginsAsync(Guid id, Guid? after, int limit, CancellationToken ct)
    {
        var path = $"api/v1/tickets/{id}/draft-origins?limit={limit}" + (after is { } cursor ? $"&after={Uri.EscapeDataString(cursor.ToString("D"))}" : string.Empty);
        return await ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Get, path),
            async (response, token) =>
            {
                var dto = await ApiCall.ReadStrictAsync<DraftOriginPageDto>(response, token).ConfigureAwait(false);
                return new DraftOriginPage([.. ApiCall.NoNulls(dto.Items)], dto.NextCursor);
            },
            ct).ConfigureAwait(false);
    }

    private Task<ApiResult<Ticket>> Command(Guid id, string operation, object body, string etag, string key, CancellationToken ct) =>
        ApiCall.SendAsync(http, ApiCall.Post($"api/v1/tickets/{id}/{operation}", body, etag, key), ReadTicket, ct);

    private async Task<ApiResult<IReadOnlyList<HistoryEntry>>> ReadHistoryAsync(Guid id, CancellationToken ct)
    {
        var all = new List<HistoryEntry>();
        long? after = null;
        var seenCursors = new HashSet<long>();
        for (var page = 0; page < MaxHistoryPages; page++)
        {
            var path = $"api/v1/tickets/{id}/history?limit=100" + (after is null ? string.Empty : $"&after={after}");
            var result = await ApiCall.SendAsync(
                http,
                new HttpRequestMessage(HttpMethod.Get, path),
                async (response, token) =>
                {
                    var dto = await ApiCall.ReadStrictAsync<HistoryPageDto>(response, token).ConfigureAwait(false);
                    ApiCall.NoNulls(dto.Items);
                    return dto;
                },
                ct).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return ApiResult<IReadOnlyList<HistoryEntry>>.Fail(result.Error!);
            }

            all.AddRange(result.Value!.Items);
            if (result.Value.NextCursor is not { } next)
            {
                return ApiResult<IReadOnlyList<HistoryEntry>>.Ok(all);
            }

            if (!seenCursors.Add(next) || (after is { } prev && next <= prev))
            {
                return ApiResult<IReadOnlyList<HistoryEntry>>.Fail(new ApiError(ApiErrorKind.Server, Code: "invalid_response"));
            }

            after = next;
        }

        return ApiResult<IReadOnlyList<HistoryEntry>>.Ok(all);
    }

    private static async Task<Ticket> ReadTicket(HttpResponseMessage response, CancellationToken ct) =>
        ToTicket(await ApiCall.ReadStrictAsync<TicketDto>(response, ct).ConfigureAwait(false), ApiCall.ETagOf(response));

    private static Ticket ToTicket(TicketDto d, string? etag) => new(
        d.Id == Guid.Empty ? throw new System.Text.Json.JsonException("empty ticket id") : d.Id,
        d.RequesterId, d.ReportedBy, d.TechnicianId, d.Title, d.Description, d.SourceChannel,
        TicketPresentation.ParseStatus(d.Status), d.Version, d.Findings ?? string.Empty, d.WorkCycle, d.VerifiedDiagnosisId, d.CreatedAt,
        etag ?? $"\"{d.Version}\"", d.EquipmentReference, d.Location, d.Department, d.PendingReason, d.PendingNote);

    private static UnassignedTicketSummary ToUnassigned(UnassignedTicketDto d) => new(
        d.Id == Guid.Empty ? throw new System.Text.Json.JsonException("empty ticket id") : d.Id,
        d.Title, d.SourceChannel, TicketPresentation.ParseStatus(d.Status), d.CreatedAt, d.Version,
        d.EquipmentReference, d.Location, d.Department);
}
