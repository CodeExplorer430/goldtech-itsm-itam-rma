using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Demo data whose answers can be held back, to place a sign-out or user switch while a request is in flight.</summary>
internal sealed class GatedTicketApi(DemoTicketApi inner) : ITicketApi
{
    /// <summary>When set, the next detail read waits for it and ignores cancellation, like a reply already on the wire.</summary>
    public TaskCompletionSource<ApiResult<TicketDetail>>? HeldDetail { get; set; }

    /// <summary>The cancellation token of every detail read, in call order.</summary>
    public List<CancellationToken> DetailTokens { get; } = [];

    /// <summary>Every write key, in call order.</summary>
    public List<string> Keys { get; } = [];

    /// <summary>The If-Match of every write, in call order.</summary>
    public List<string> ETags { get; } = [];

    /// <summary>When set, the next write is applied by the demo server but answered with this error.</summary>
    public ApiError? LoseNextAnswer { get; set; }

    public Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct) => inner.ListAsync(cursor, limit, ct);

    public Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct) => inner.GetUnassignedAsync(cursor, limit, ct);

    public Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct)
    {
        DetailTokens.Add(ct);
        if (HeldDetail is not { } held)
        {
            return inner.GetDetailAsync(id, ct);
        }

        HeldDetail = null;
        return held.Task;
    }

    public Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string key, string? note, CancellationToken ct) =>
        Write(etag, key, inner.ClaimAsync(id, etag, key, note, ct));

    public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string key, CancellationToken ct) => Write(etag, key, inner.StartAsync(id, etag, key, ct));

    public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string key, CancellationToken ct, DraftOrigin? origin = null) =>
        Write(etag, key, inner.AddWorkLogAsync(id, text, etag, key, ct, origin));

    public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string key, CancellationToken ct) =>
        Write(etag, key, inner.SaveFindingsAsync(id, text, etag, key, ct));

    public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string key, string? pendingReason, string? pendingNote, CancellationToken ct) =>
        Write(etag, key, inner.SetPendingAsync(id, etag, key, pendingReason, pendingNote, ct));

    public Task<ApiResult<Ticket>> SaveDiagnosisAsync(
        Guid id, string diagnosis, string evidence, string etag, string key, CancellationToken ct,
        string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved) =>
        Write(etag, key, inner.SaveDiagnosisAsync(id, diagnosis, evidence, etag, key, ct, causeStatus, outcomeStatus));

    public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string text, string etag, string key, CancellationToken ct) =>
        Write(etag, key, inner.ResolveAsync(id, text, etag, key, ct));

    private async Task<ApiResult<Ticket>> Write(string etag, string key, Task<ApiResult<Ticket>> call)
    {
        ETags.Add(etag);
        Keys.Add(key);
        var result = await call;
        if (LoseNextAnswer is not { } lost)
        {
            return result;
        }

        LoseNextAnswer = null;
        return ApiResult<Ticket>.Fail(lost);
    }
}
