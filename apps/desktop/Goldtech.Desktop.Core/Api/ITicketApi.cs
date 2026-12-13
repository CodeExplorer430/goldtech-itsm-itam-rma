using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Port to the ticket API (reviewed contract: docs/api/openapi-v1.json). Every write sends the ticket's quoted ETag as
/// If-Match and an Idempotency-Key; the server decides authorization and lifecycle rules.
/// </summary>
public interface ITicketApi
{
    Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct);

    Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct);

    Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct);

    Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string idempotencyKey, string? note, CancellationToken ct);

    Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string idempotencyKey, CancellationToken ct);

    /// <summary>
    /// Appends a work log. <paramref name="origin"/> is set only when the text is an accepted AI draft; a manual save passes
    /// null and the request body carries no <c>draftOrigin</c> at all.
    /// </summary>
    Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct, DraftOrigin? origin = null);

    Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct);

    Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string idempotencyKey, string? pendingReason, string? pendingNote, CancellationToken ct);

    Task<ApiResult<Ticket>> SaveDiagnosisAsync(
        Guid id,
        string diagnosis,
        string evidence,
        string etag,
        string idempotencyKey,
        CancellationToken ct,
        string causeStatus = TicketPresentation.ConfirmedCause,
        string outcomeStatus = TicketPresentation.VerifiedResolved);

    Task<ApiResult<Ticket>> ResolveAsync(Guid id, string resolutionText, string etag, string idempotencyKey, CancellationToken ct);

    Task<ApiResult<DraftOriginPage>> GetDraftOriginsAsync(Guid id, Guid? after, int limit, CancellationToken ct) =>
        Task.FromResult(ApiResult<DraftOriginPage>.Ok(new DraftOriginPage([], null)));
}

public sealed record AcceptedDraftOriginRecord(
    Guid Id,
    Guid TicketId,
    Guid ActorId,
    string Operation,
    string SourceText,
    string AcceptedText,
    long AcceptedTicketVersion,
    DateTimeOffset At);

public sealed record DraftOriginPage(IReadOnlyList<AcceptedDraftOriginRecord> Items, Guid? NextCursor);
