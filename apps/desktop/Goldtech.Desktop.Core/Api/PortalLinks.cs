using System.Text.Json;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Builds and validates links to the companion Web Portal (WFA-05 / ADR-0002) without adding duplicate WPF intake forms.
/// Only HTTPS origins or loopback HTTP origins are ever allowed before launching the system browser.
/// </summary>
public static class PortalLinks
{
    public const string EnvironmentVariable = "GOLDTECH_PORTAL_BASE";
    public const string SettingsProperty = "portalBaseUrl";
    public const string ManualIntakePath = "/manual-intake";

    /// <summary>
    /// Resolves the manual-intake URL from environment, optional settings file, or the configured API origin.
    /// Non-loopback HTTPS origins must match <paramref name="approvedOrigins"/> or <paramref name="apiBaseAddress"/>.
    /// </summary>
    public static Uri? ResolveManualIntakeUri(
        string? portalEnvironment,
        string? settingsFolder,
        Uri? apiBaseAddress,
        string? approvedOrigins = null)
    {
        if (!string.IsNullOrWhiteSpace(portalEnvironment))
        {
            return TryBuildApprovedManualIntakeUri(portalEnvironment, approvedOrigins, apiBaseAddress);
        }

        if (ReadSettingsOrigin(settingsFolder) is { } fromFile)
        {
            return TryBuildApprovedManualIntakeUri(fromFile, approvedOrigins, apiBaseAddress);
        }

        return apiBaseAddress is null
            ? null
            : TryBuildApprovedManualIntakeUri(apiBaseAddress.GetLeftPart(UriPartial.Authority), approvedOrigins, apiBaseAddress);
    }

    /// <summary>
    /// Validates an origin string against scheme, structure, and the approved portal/API origin policy.
    /// Loopback origins are permitted for local development; non-loopback HTTPS origins must match an approved origin or API origin.
    /// </summary>
    public static Uri? TryBuildApprovedManualIntakeUri(string? configuredOrigin, string? approvedOrigins, Uri? apiBaseAddress = null)
    {
        var candidate = TryBuildManualIntakeUri(configuredOrigin);
        if (candidate is null)
        {
            return null;
        }

        if (candidate.IsLoopback)
        {
            return candidate;
        }

        if (apiBaseAddress is { IsAbsoluteUri: true } && SameOrigin(candidate, apiBaseAddress))
        {
            return candidate;
        }

        foreach (var entry in (approvedOrigins ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ApiOptions.TryCreate(entry, out _)?.BaseAddress is { } approved
                && approved.Scheme == Uri.UriSchemeHttps
                && SameOrigin(candidate, approved))
            {
                return candidate;
            }
        }

        return null;
    }

    private static bool SameOrigin(Uri left, Uri right) =>
        Uri.Compare(left, right, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>Validates an origin string and appends <see cref="ManualIntakePath"/>. Returns null for unsafe or malformed values.</summary>
    public static Uri? TryBuildManualIntakeUri(string? configuredOrigin)
    {
        if (string.IsNullOrWhiteSpace(configuredOrigin)
            || !Uri.TryCreate(configuredOrigin.Trim(), UriKind.Absolute, out var origin)
            || !IsAllowedScheme(origin)
            || origin.UserInfo.Length > 0
            || origin.Query.Length > 0
            || origin.Fragment.Length > 0
            || origin.AbsolutePath != "/")
        {
            return null;
        }

        var target = new Uri(origin, ManualIntakePath);
        return TryValidateManualIntakeUri(target);
    }

    /// <summary>Final check right before handing a URI to the OS shell.</summary>
    public static Uri? TryValidateManualIntakeUri(Uri? candidate)
    {
        if (candidate is null
            || !candidate.IsAbsoluteUri
            || !IsAllowedScheme(candidate)
            || candidate.UserInfo.Length > 0
            || candidate.Query.Length > 0
            || candidate.Fragment.Length > 0
            || !string.Equals(candidate.AbsolutePath, ManualIntakePath, StringComparison.Ordinal))
        {
            return null;
        }

        return candidate;
    }

    private static bool IsAllowedScheme(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    private static string? ReadSettingsOrigin(string? settingsFolder)
    {
        if (settingsFolder is null)
        {
            return null;
        }

        var path = Path.Combine(settingsFolder, ApiOptions.SettingsFile);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty(SettingsProperty, out var value)
                && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
        }

        return null;
    }
}
