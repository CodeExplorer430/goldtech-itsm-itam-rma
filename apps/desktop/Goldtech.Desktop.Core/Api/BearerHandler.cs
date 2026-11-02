using System.Net.Http.Headers;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Attaches the in-memory session token to requests for the configured API origin only. A request to any other
/// scheme, host or port is sent without credentials, so a misrouted URL can never disclose the token.
/// </summary>
public sealed class BearerHandler(SessionState session, Uri apiBase) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = null;
        if (session.AccessToken is { } token && IsApiOrigin(request.RequestUri))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return base.SendAsync(request, cancellationToken);
    }

    private bool IsApiOrigin(Uri? uri) =>
        uri is { IsAbsoluteUri: true }
        && uri.Scheme == apiBase.Scheme
        && string.Equals(uri.Host, apiBase.Host, StringComparison.OrdinalIgnoreCase)
        && uri.Port == apiBase.Port;
}
