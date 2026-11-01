using System.Net.Http.Headers;

namespace Goldtech.Desktop.Core.Api;

/// <summary>Attaches the in-memory session token to API requests. The token never leaves this handler or the session.</summary>
public sealed class BearerHandler(SessionState session) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (session.AccessToken is { } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
