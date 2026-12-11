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

    /// <summary>Resolves the manual-intake URL from environment, optional settings file, or the configured API origin.</summary>
    public static Uri? ResolveManualIntakeUri(string? portalEnvironment, string? settingsFolder, Uri? apiBaseAddress)
    {
        if (!string.IsNullOrWhiteSpace(portalEnvironment))
        {
            return TryBuildManualIntakeUri(portalEnvironment);
        }

        if (ReadSettingsOrigin(settingsFolder) is { } fromFile)
        {
            return TryBuildManualIntakeUri(fromFile);
        }

        return apiBaseAddress is null ? null : TryBuildManualIntakeUri(apiBaseAddress.GetLeftPart(UriPartial.Authority));
    }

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
