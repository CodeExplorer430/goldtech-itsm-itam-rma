using System.Text.Json;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Builds and validates links to the companion Web Portal (WFA-05 / ADR-0002 / ACC-13) without duplicating Web forms in WPF.
/// Only HTTPS origins or loopback HTTP origins for canonical allowlisted paths are ever allowed before launching the system browser.
/// </summary>
public static class PortalLinks
{
    public const string EnvironmentVariable = "GOLDTECH_PORTAL_BASE";
    public const string SettingsProperty = "portalBaseUrl";
    public const string ManualIntakePath = "/manual-intake";
    public const string ForgotPasswordPath = "/forgot-password";
    public const string AccountSecurityPath = "/account";
    public const string ResetPasswordPath = "/reset-password";
    public const string ActivateAccountPath = "/activate";

    private static readonly HashSet<string> AllowedPaths = new(StringComparer.Ordinal)
    {
        ManualIntakePath,
        ForgotPasswordPath,
        AccountSecurityPath,
        ResetPasswordPath,
        ActivateAccountPath,
    };

    /// <summary>True only for canonical companion Web Portal paths allowed to open from WPF.</summary>
    public static bool IsAllowedPath(string? path) =>
        path is not null && AllowedPaths.Contains(path);

    /// <summary>
    /// Resolves a canonical Web Portal URL from environment, optional settings file, or the configured API origin.
    /// Non-loopback HTTPS origins must match <paramref name="approvedOrigins"/> or <paramref name="apiBaseAddress"/>.
    /// </summary>
    public static Uri? ResolvePortalUri(
        Uri? apiBaseAddress,
        string path,
        string? portalEnvironment = null,
        string? settingsFolder = null,
        string? approvedOrigins = null)
    {
        if (!IsAllowedPath(path))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(portalEnvironment))
        {
            return TryBuildApprovedPortalUri(portalEnvironment, path, approvedOrigins, apiBaseAddress);
        }

        if (ReadSettingsOrigin(settingsFolder) is { } fromFile)
        {
            return TryBuildApprovedPortalUri(fromFile, path, approvedOrigins, apiBaseAddress);
        }

        return apiBaseAddress is { IsAbsoluteUri: true }
            ? TryBuildApprovedPortalUri(apiBaseAddress.GetLeftPart(UriPartial.Authority), path, approvedOrigins, apiBaseAddress)
            : null;
    }

    /// <summary>
    /// Validates an origin string and canonical path against scheme, structure, and the approved portal/API origin policy.
    /// Loopback origins are permitted for local development; non-loopback HTTPS origins must match an approved origin or API origin.
    /// </summary>
    public static Uri? TryBuildApprovedPortalUri(
        string? configuredOrigin,
        string path,
        string? approvedOrigins = null,
        Uri? apiBaseAddress = null)
    {
        var candidate = TryBuildPortalUri(configuredOrigin, path);
        if (candidate is null)
        {
            return null;
        }

        return IsApprovedOrigin(candidate, approvedOrigins, apiBaseAddress) ? candidate : null;
    }

    /// <summary>Validates an origin string and appends an allowlisted canonical path. Returns null for unsafe or malformed values.</summary>
    public static Uri? TryBuildPortalUri(string? configuredOrigin, string path)
    {
        if (!IsAllowedPath(path) || string.IsNullOrWhiteSpace(configuredOrigin))
        {
            return null;
        }

        var trimmed = configuredOrigin.Trim();
        if (trimmed.Contains('?')
            || trimmed.Contains('#')
            || !Uri.TryCreate(trimmed, UriKind.Absolute, out var origin)
            || !IsAllowedScheme(origin)
            || origin.UserInfo.Length > 0
            || origin.Query.Length > 0
            || origin.Fragment.Length > 0
            || origin.AbsolutePath != "/")
        {
            return null;
        }

        var target = new Uri(origin, path);
        return TryValidatePortalUri(target, path);
    }

    /// <summary>
    /// Final check right before handing a portal URI to the OS shell.
    /// Enforces allowlisted exact path, HTTPS (or loopback HTTP), zero UserInfo/Query/Fragment, and optional approved origin policy.
    /// </summary>
    public static Uri? TryValidatePortalUri(
        Uri? uri,
        string expectedPath,
        string? approvedOrigins = null,
        Uri? apiBaseAddress = null)
    {
        if (!IsAllowedPath(expectedPath)
            || uri is null
            || !uri.IsAbsoluteUri
            || !IsAllowedScheme(uri)
            || uri.UserInfo.Length > 0
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0
            || uri.OriginalString.Contains('?')
            || uri.OriginalString.Contains('#')
            || !string.Equals(uri.AbsolutePath, expectedPath, StringComparison.Ordinal))
        {
            return null;
        }

        if ((approvedOrigins is not null || apiBaseAddress is not null)
            && !IsApprovedOrigin(uri, approvedOrigins, apiBaseAddress))
        {
            return null;
        }

        return uri;
    }

    /// <summary>
    /// Resolves the manual-intake URL from environment, optional settings file, or the configured API origin.
    /// Non-loopback HTTPS origins must match <paramref name="approvedOrigins"/> or <paramref name="apiBaseAddress"/>.
    /// </summary>
    public static Uri? ResolveManualIntakeUri(
        string? portalEnvironment,
        string? settingsFolder,
        Uri? apiBaseAddress,
        string? approvedOrigins = null) =>
        ResolvePortalUri(apiBaseAddress, ManualIntakePath, portalEnvironment, settingsFolder, approvedOrigins);

    /// <summary>
    /// Validates an origin string against scheme, structure, and the approved portal/API origin policy.
    /// Loopback origins are permitted for local development; non-loopback HTTPS origins must match an approved origin or API origin.
    /// </summary>
    public static Uri? TryBuildApprovedManualIntakeUri(string? configuredOrigin, string? approvedOrigins, Uri? apiBaseAddress = null) =>
        TryBuildApprovedPortalUri(configuredOrigin, ManualIntakePath, approvedOrigins, apiBaseAddress);

    /// <summary>Validates an origin string and appends <see cref="ManualIntakePath"/>. Returns null for unsafe or malformed values.</summary>
    public static Uri? TryBuildManualIntakeUri(string? configuredOrigin) =>
        TryBuildPortalUri(configuredOrigin, ManualIntakePath);

    /// <summary>Final check right before handing a manual-intake URI to the OS shell.</summary>
    public static Uri? TryValidateManualIntakeUri(Uri? candidate) =>
        TryValidatePortalUri(candidate, ManualIntakePath);

    private static bool IsApprovedOrigin(Uri candidate, string? approvedOrigins, Uri? apiBaseAddress)
    {
        if (candidate.IsLoopback)
        {
            return true;
        }

        if (apiBaseAddress is { IsAbsoluteUri: true }
            && IsAllowedScheme(apiBaseAddress)
            && SameOrigin(candidate, apiBaseAddress))
        {
            return true;
        }

        foreach (var entry in (approvedOrigins ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ApiOptions.TryCreate(entry, out _)?.BaseAddress is { } approved
                && approved.Scheme == Uri.UriSchemeHttps
                && SameOrigin(candidate, approved))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameOrigin(Uri left, Uri right) =>
        Uri.Compare(left, right, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) == 0;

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
