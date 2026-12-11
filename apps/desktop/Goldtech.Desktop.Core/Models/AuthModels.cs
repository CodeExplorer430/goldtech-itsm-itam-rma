namespace Goldtech.Desktop.Core.Models;

public sealed record LoginResult(string AccessToken, DateTimeOffset ExpiresAt);

/// <summary>Identity and roles reported by the server. Used only to shape the UI; the API re-authorizes every call.</summary>
public sealed record CurrentUser(Guid Id, IReadOnlyList<string> Roles)
{
    public bool IsTechnician => Roles.Contains("Technician");

    public bool IsSupervisor => Roles.Contains("Supervisor");

    public bool CanViewUnassigned => IsTechnician || IsSupervisor;
}
