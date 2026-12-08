namespace Goldtech.Desktop.Core.Api;

/// <summary>API location. HTTPS is required; plain HTTP is accepted only for loopback development hosts.</summary>
public sealed record ApiOptions(Uri BaseAddress)
{
    public const string EnvironmentVariable = "GOLDTECH_API_BASE";

    public static ApiOptions? TryCreate(string? value, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri))
        {
            problem = $"Set {EnvironmentVariable} to the API address, for example https://localhost:7443/.";
            return null;
        }

        var loopbackHttp = uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback;
        if (uri.Scheme != Uri.UriSchemeHttps && !loopbackHttp)
        {
            problem = "The API address must use HTTPS (plain HTTP is allowed only for localhost).";
            return null;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query))
        {
            problem = "The API address must not contain credentials or a query string.";
            return null;
        }

        var normalized = uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
        return new ApiOptions(normalized);
    }
}
