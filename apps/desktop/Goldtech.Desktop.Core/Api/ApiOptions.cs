using System.Text.Json;

namespace Goldtech.Desktop.Core.Api;

/// <summary>API location. HTTPS is required; plain HTTP is accepted only for loopback development hosts.</summary>
public sealed record ApiOptions(Uri BaseAddress)
{
    public const string EnvironmentVariable = "GOLDTECH_API_BASE";

    /// <summary>Optional file beside the executable: <c>{ "apiBaseUrl": "https://..." }</c>. The environment variable wins.</summary>
    public const string SettingsFile = "goldtech.settings.json";

    /// <summary>
    /// The configured API: environment variable, else the settings file in <paramref name="folder"/>, else
    /// <paramref name="fallback"/>. A file that is present but wrong is a problem, never skipped: it decides where passwords go.
    /// </summary>
    public static ApiOptions? Resolve(string? environment, string? folder, string fallback, out string? problem)
    {
        var path = folder is null ? null : Path.Combine(folder, SettingsFile);
        if (environment is not null || path is null || !File.Exists(path))
        {
            return TryCreate(environment ?? fallback, out problem);
        }

        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("apiBaseUrl", out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                var options = TryCreate(value.GetString(), out problem);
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
