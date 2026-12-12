namespace Goldtech.Api.Security;

internal static class InputText
{
    public static bool HasNul(string? value) => value is not null && value.IndexOf('\0') >= 0;

    public static bool HasAnyNul(params string?[] values)
    {
        foreach (var value in values)
        {
            if (HasNul(value))
                return true;
        }
        return false;
    }
}
