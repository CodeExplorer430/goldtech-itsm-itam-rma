using System.Text.Json;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// API location: an origin only. HTTPS is required; plain HTTP is accepted only for loopback development hosts. A configured
/// address may name this computer or an origin approved when the app was built, nothing else: it decides where passwords go.
/// </summary>
public sealed record ApiOptions(Uri BaseAddress)
{
    public const string EnvironmentVariable = "GOLDTECH_API_BASE";

    /// <summary>Optional file beside the executable: <c>{ "apiBaseUrl": "https://..." }</c>. The environment variable wins.</summary>
    public const string SettingsFile = "goldtech.settings.json";

    /// <summary>
    /// The configured API: environment variable, else the settings file in <paramref name="folder"/>, else
    /// <paramref name="fallback"/>. A file that is present but wrong is a problem, never skipped: it decides where passwords go.
    /// <paramref name="approvedOrigins"/> is the build's semicolon-separated https origins; empty allows loopback only.
    /// </summary>
    public static ApiOptions? Resolve(string? environment, string? folder, string fallback, string? approvedOrigins, out string? problem)
    {
        var path = folder is null ? null : Path.Combine(folder, SettingsFile);
        if (environment is not null || path is null || !File.Exists(path))
        {
            return Allowed(environment ?? fallback, approvedOrigins, out problem);
        }

        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("apiBaseUrl", out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                var options = Allowed(value.GetString(), approvedOrigins, out problem);
                problem = problem is null ? null : $"{SettingsFile}: {problem}";
                return options;
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
        }

        problem = $"{SettingsFile} must be readable JSON with an \"apiBaseUrl\" text value.";
        return null;
    }

    private static ApiOptions? Allowed(string? value, string? approvedOrigins, out string? problem)
    {
        var options = TryCreate(value, out problem);
        if (options is null || options.BaseAddress.IsLoopback || (approvedOrigins ?? string.Empty).Split(';').Any(entry =>
                TryCreate(entry, out _)?.BaseAddress is { } approved && approved.Scheme == Uri.UriSchemeHttps
                && Uri.Compare(approved, options.BaseAddress, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0))
        {
            return options;
        }

        problem = "This build does not allow that server. It connects only to this computer (localhost) or to a server approved when it was built.";
        return null;
    }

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

        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath != "/")
        {
            problem = "The API address must be a server only, without a path, credentials, query string or fragment.";
            return null;
        }

        return new ApiOptions(uri);
    }
}
