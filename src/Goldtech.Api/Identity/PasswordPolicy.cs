using System.Text.RegularExpressions;
using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.AspNetCore.Identity;

namespace Goldtech.Api.Identity;

public static class AccountRoles
{
    public const string AccountAdminRole = "AccountAdmin";
    public static readonly string[] OrdinaryRoles = ["Requester", "Technician", "Supervisor", "AssetAdmin", "ServiceStaff"];
    public static readonly string[] AllRoles = ["Requester", "Technician", "Supervisor", "AssetAdmin", "ServiceStaff", AccountAdminRole];
    public static readonly string[] AccessCategories = ["Employee", "Intern", "Contractor", "Affiliated"];
    public static readonly TimeSpan ReauthWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DefaultResetTtl = TimeSpan.FromMinutes(20);
    public static readonly TimeSpan DefaultActivationTtl = TimeSpan.FromHours(24);
    public const string PurposeActivation = "activation";
    public const string PurposePasswordReset = "password_reset";

    private static readonly Regex UsernamePattern = new(@"^[A-Za-z0-9][A-Za-z0-9._@+-]{2,119}$", RegexOptions.Compiled);

    public static bool IsValidUsername(string? username) =>
        !string.IsNullOrWhiteSpace(username) && !InputText.HasNul(username) && UsernamePattern.IsMatch(username);

    public static bool IsOrdinaryRole(string role) => OrdinaryRoles.Contains(role, StringComparer.Ordinal);
    public static bool IsKnownRole(string role) => AllRoles.Contains(role, StringComparer.Ordinal);
    public static bool IsValidAccessCategory(string category) => AccessCategories.Contains(category, StringComparer.Ordinal);
}

public static class PasswordPolicy
{
    public const int MinLength = 15;
    public const int MaxLength = 1024;

    // Representative compromised/common passwords and passphrases screened per NIST SP 800-63B-4.
    private static readonly HashSet<string> BlockedPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "password1234567", "password12345678", "123456789012345", "1234567890123456",
        "qwertyuiopasdfg", "qwerty123456789", "correcthorsebatterystaple", "letmein12345678",
        "welcome12345678", "goldtech1234567", "goldtechpassword", "goldtechserviceportal",
        "changeme1234567", "administrator123", "aaaaaaaaaaaaaaa", "000000000000000",
        "iloveyou1234567", "trustno11234567", "adminadminadmin", "passwordpassword"
    };

    public static string? Validate(string? password, string? username)
    {
        if (string.IsNullOrEmpty(password) || InputText.HasNul(password))
            return "invalid_password";
        if (password.Length < MinLength)
            return "password_too_short";
        if (password.Length > MaxLength)
            return "password_too_long";
        if (string.IsNullOrWhiteSpace(password))
            return "password_blank";
        if (password.Distinct().Count() <= 2)
            return "password_too_weak";

        var compact = new string(password.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (BlockedPasswords.Contains(password.Trim()) || BlockedPasswords.Contains(compact))
            return "password_compromised";

        if (!string.IsNullOrWhiteSpace(username))
        {
            var trimmed = username.Trim();
            if (trimmed.Length >= 4 && password.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
                return "password_contains_username";
            var localPart = trimmed.Split('@', 2)[0];
            if (localPart.Length >= 4 && password.Contains(localPart, StringComparison.OrdinalIgnoreCase))
                return "password_contains_username";
        }

        return null;
    }
}

public sealed class GoldtechPasswordValidator : IPasswordValidator<User>
{
    public Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user, string? password)
    {
        var error = PasswordPolicy.Validate(password, user.UserName);
        if (error is null)
            return Task.FromResult(IdentityResult.Success);
        return Task.FromResult(IdentityResult.Failed(new IdentityError
        {
            Code = error,
            Description = "Password does not meet the 15-character security policy."
        }));
    }
}
