using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Goldtech.Api.Data;
using Goldtech.Api.Security;

namespace Goldtech.Api.Helpdesk;

public record TicketPage(List<Ticket> Items, string? NextCursor);
public record UnassignedTicketSummary(
    Guid Id,
    string Title,
    string SourceChannel,
    string Status,
    DateTimeOffset CreatedAt,
    long Version,
    string? EquipmentReference,
    string? Location,
    string? Department);
public record UnassignedTicketPage(List<UnassignedTicketSummary> Items, string? NextCursor);
public record HistoryPage(List<AuditEvent> Items, long? NextCursor);
public record CreateTicket(
    string Title,
    string Description,
    string SourceChannel = "Web",
    Guid? RequesterId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DraftOriginInput? DraftOrigin = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EquipmentReference = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Location = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Department = null);
public record DiagnosisRequest(
    string Diagnosis,
    string Evidence,
    string? CauseStatus = null,
    string? OutcomeStatus = null);
public record FindingsRequest(string Text);
public record ClaimRequest(string? Note = null);
public record PendingRequest(string? PendingReason = null, string? PendingNote = null);
public record TicketCommand(
    Guid? TechnicianId = null,
    string? Text = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DraftOriginInput? DraftOrigin = null);

internal static class TicketRules
{
    public static readonly string[] SourceChannels = ["Web", "Phone", "Viber", "WalkIn", "VoIP"];
    public static readonly string[] CauseStatuses = ["ConfirmedCause", "CauseUnconfirmed", "NotApplicable"];
    public static readonly string[] OutcomeStatuses = ["VerifiedResolved", "WorkaroundApplied", "NotReproduced", "Unresolved"];
    public static readonly string[] ResolutionOutcomes = ["VerifiedResolved", "WorkaroundApplied", "NotReproduced"];
    public static readonly string[] PendingReasons =
    [
        "WaitingForParts",
        "WaitingForEmployee",
        "WaitingForExternalApproval",
        "WaitingForVendor",
        "FurtherCheckingNeeded"
    ];

    public static bool TryNormalizeOptionalContext(string? value, out string? normalized)
    {
        if (value is null)
        {
            normalized = null;
            return true;
        }
        if (InputText.HasNul(value))
        {
            normalized = null;
            return false;
        }
        var trimmed = value.Trim();
        if (trimmed.Length > 120)
        {
            normalized = null;
            return false;
        }
        normalized = trimmed.Length == 0 ? null : trimmed;
        return true;
    }

    public static bool TryParseCursor(string cursor, out DateTimeOffset createdAt, out Guid id)
    {
        createdAt = default;
        id = default;
        try
        {
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|');
            if (parts.Length != 2) return false;
            createdAt = DateTimeOffset.ParseExact(parts[0], "O", CultureInfo.InvariantCulture).ToUniversalTime();
            id = Guid.Parse(parts[1]);
            return true;
        }
        catch (Exception e) when (e is FormatException or IndexOutOfRangeException)
        {
            return false;
        }
    }

    public static string EncodeCursor(DateTimeOffset createdAt, Guid id) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{createdAt:O}|{id}"));
}
