using System.Net;
using System.Net.Http.Headers;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Attaches the in-memory session token to requests for the configured API origin only. A request to any other
/// scheme, host or port is sent without credentials, so a misrouted URL can never disclose the token. A 401 that arrives after
/// the token changed (sign-out, or a new sign-in) is raised as <see cref="StaleSessionException"/>, so it cannot expire the new session.
/// </summary>
public sealed class BearerHandler(SessionState session, Uri apiBase) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = null;
        var sentWith = session.AccessToken;
        var sentGeneration = session.Generation;
        if (sentWith is not null && IsApiOrigin(request.RequestUri))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", sentWith);
        }

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized && (sentWith != session.AccessToken || sentGeneration != session.Generation))
        {
            response.Dispose();
            throw new StaleSessionException();
        }

        return response;
    }

    private bool IsApiOrigin(Uri? uri) =>
        uri is { IsAbsoluteUri: true }
        && uri.Scheme == apiBase.Scheme
        && string.Equals(uri.Host, apiBase.Host, StringComparison.OrdinalIgnoreCase)
        && uri.Port == apiBase.Port;
}

/// <summary>The refused token had already been replaced or dropped when the 401 arrived.</summary>
public sealed class StaleSessionException : Exception;
