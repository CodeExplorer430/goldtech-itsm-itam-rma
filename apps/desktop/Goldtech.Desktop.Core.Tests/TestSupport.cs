using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Tests;

internal static class TestSupport
{
    public static SessionState SignedInTechnician(Guid? id = null, params string[] roles)
    {
        var session = new SessionState();
        session.SignIn(
            new LoginResult("test-token", DateTimeOffset.UtcNow.AddHours(8)),
            new CurrentUser(id ?? DemoTicketApi.TechnicianId, roles.Length == 0 ? ["Technician"] : roles));
        return session;
    }
}

/// <summary>Records the idempotency key of every write while delegating to the demo adapter.</summary>
internal sealed class RecordingApi(DemoTicketApi inner) : ITicketApi
{
    public List<string> Keys { get; } = [];

    /// <summary>The draft origin of every work-log write (null for manual saves), in call order.</summary>
    public List<DraftOrigin?> Origins { get; } = [];

    public Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct) => inner.ListAsync(cursor, limit, ct);

    public Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct) => inner.GetUnassignedAsync(cursor, limit, ct);

    public Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct) => inner.GetDetailAsync(id, ct);

    public Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string key, string? note, CancellationToken ct) => Record(key, inner.ClaimAsync(id, etag, key, note, ct));

    public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string key, CancellationToken ct) => Record(key, inner.StartAsync(id, etag, key, ct));

    public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string key, CancellationToken ct, DraftOrigin? origin = null)
    {
        Origins.Add(origin);
        return Record(key, inner.AddWorkLogAsync(id, text, etag, key, ct, origin));
    }

    public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string key, CancellationToken ct) => Record(key, inner.SaveFindingsAsync(id, text, etag, key, ct));

    public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string key, string? pendingReason, string? pendingNote, CancellationToken ct) =>
        Record(key, inner.SetPendingAsync(id, etag, key, pendingReason, pendingNote, ct));

    public Task<ApiResult<Ticket>> SaveDiagnosisAsync(
        Guid id, string diagnosis, string evidence, string etag, string key, CancellationToken ct,
        string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved) =>
        Record(key, inner.SaveDiagnosisAsync(id, diagnosis, evidence, etag, key, ct, causeStatus, outcomeStatus));

    public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string text, string etag, string key, CancellationToken ct) => Record(key, inner.ResolveAsync(id, text, etag, key, ct));

    private Task<ApiResult<Ticket>> Record(string key, Task<ApiResult<Ticket>> call)
    {
        Keys.Add(key);
        return call;
    }
}

internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<Seen> Requests { get; } = [];

    public sealed record Seen(HttpMethod Method, string PathAndQuery, Dictionary<string, string> Headers, string Body);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new Seen(request.Method, request.RequestUri!.PathAndQuery, headers, body));
        return respond(request);
    }

    public static HttpResponseMessage Json(string json, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK, string? etag = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
        if (etag is not null)
        {
            response.Headers.TryAddWithoutValidation("ETag", etag);
        }

        return response;
    }

    public static HttpClient Client(StubHandler handler) => new(handler) { BaseAddress = new Uri("https://api.test/") };
}
