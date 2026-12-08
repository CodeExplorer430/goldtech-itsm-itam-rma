using System.Net;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// Stub server for adapter tests that checks both directions against the pinned contract snapshot: every request the adapter
/// sends and every canned response the test replays. Tests assert <see cref="Violations"/> is empty, so a drifting route,
/// header, query name or body shape fails here. Statuses the contract does not declare are listed in
/// <see cref="UndeclaredStatuses"/> (transport faults such as 500 are allowed) rather than rejected.
/// </summary>
internal sealed class ContractStubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<StubHandler.Seen> Requests { get; } = [];

    public List<string> Violations { get; } = [];

    public List<string> UndeclaredStatuses { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new StubHandler.Seen(request.Method, request.RequestUri!.PathAndQuery, headers, body));
        Violations.AddRange(ContractSnapshot.Validate(request, body).Select(v => $"request {request.Method} {request.RequestUri.AbsolutePath}: {v}"));

        var response = respond(request);
        var status = (int)response.StatusCode;
        var operation = ContractSnapshot.FindOperation(request.Method, request.RequestUri.AbsolutePath);
        if (operation is { } op && !op.GetProperty("responses").TryGetProperty(status.ToString(System.Globalization.CultureInfo.InvariantCulture), out _))
        {
            UndeclaredStatuses.Add($"{request.Method} {request.RequestUri.AbsolutePath} -> {status}");
        }
        else if (response.Content is not null && response.StatusCode != HttpStatusCode.NoContent)
        {
            var json = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(json))
            {
                Violations.AddRange(ContractSnapshot.ValidateResponse(request.Method, request.RequestUri.AbsolutePath, status, json)
                    .Select(v => $"response {request.Method} {request.RequestUri.AbsolutePath} {status}: {v}"));
            }
        }

        return response;
    }

    public static HttpClient Client(ContractStubHandler handler) => new(handler) { BaseAddress = new Uri("https://api.test/") };
}
