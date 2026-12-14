namespace Goldtech.Api.Identity;

public record AccountSummary(
    Guid Id, string Username, string? DisplayName, string? Department, string? SupportedOrganization,
    string? Site, string AccessCategory, DateTimeOffset? AccessExpiresAt, bool Enabled,
    bool PendingActivation, bool IsLockedOut, bool IsProtected, long AccountVersion, string[] Roles);

public record AccountPage(List<AccountSummary> Items, string? NextCursor);

public record AccountResponsibilities(
    int ActiveTickets, int PendingTickets, int AssignedAssets, int CustodyAssets,
    int AssignedRmaCases, int ActiveSessions);

public record CreateAccountRequest(
    string Username, string? DisplayName, string? Department, string? SupportedOrganization,
    string? Site, string? AccessCategory, DateTimeOffset? AccessExpiresAt, string[]? Roles);

public record CreateAccountResponse(AccountSummary Account, string ActivationCode, DateTimeOffset ExpiresAt);
public record UpdateAccountRequest(
    string? DisplayName, string? Department, string? SupportedOrganization,
    string? Site, string? AccessCategory, DateTimeOffset? AccessExpiresAt, bool ClearAccessExpiresAt = false);
public record UpdateRolesRequest(string[] Roles);
public record AccountActionReasonRequest(string? Reason);
public record IssuePasswordResetRequest(bool VerificationConfirmed = false, string? VerificationChannel = null, string? Reason = null);
public record ReactivateAccountRequest(DateTimeOffset? AccessExpiresAt = null, bool ClearAccessExpiresAt = false, string? Reason = null);
public record IssuedCodeResponse(string Code, DateTimeOffset ExpiresAt, string Purpose);
public record DisableAccountResponse(AccountSummary Account, AccountResponsibilities OutstandingResponsibilities);
