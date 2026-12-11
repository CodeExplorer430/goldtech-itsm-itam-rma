namespace Goldtech.Desktop.Core.Models;

/// <summary>Frozen /api/v1 ticket statuses (ADR-0007). Anything else maps to <see cref="Unknown"/> and is shown as text.</summary>
public enum TicketStatus { Unknown, Open, Assigned, InProgress, Resolved, Closed }

/// <summary>Label/value pair for ComboBox items so screen readers always announce the plain label.</summary>
public sealed record ChoiceOption(string Label, string? Value);

public static class TicketPresentation
{
    public const string ConfirmedCause = "ConfirmedCause";
    public const string CauseUnconfirmed = "CauseUnconfirmed";
    public const string NotApplicable = "NotApplicable";

    public const string VerifiedResolved = "VerifiedResolved";
    public const string WorkaroundApplied = "WorkaroundApplied";
    public const string NotReproduced = "NotReproduced";
    public const string Unresolved = "Unresolved";

    public const string WaitingForParts = "WaitingForParts";
    public const string WaitingForEmployee = "WaitingForEmployee";
    public const string WaitingForExternalApproval = "WaitingForExternalApproval";
    public const string WaitingForVendor = "WaitingForVendor";
    public const string FurtherCheckingNeeded = "FurtherCheckingNeeded";

    public const string LegacyUnknown = "LegacyUnknown";
    public const string LegacyUnrecordedLabel = "Not recorded (legacy)";

    public static readonly IReadOnlySet<string> CauseStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        ConfirmedCause, CauseUnconfirmed, NotApplicable,
    };

    public static readonly IReadOnlySet<string> OutcomeStatuses = new HashSet<string>(StringComparer.Ordinal)
    {
        VerifiedResolved, WorkaroundApplied, NotReproduced, Unresolved,
    };

    public static readonly IReadOnlySet<string> ResolutionEligibleOutcomes = new HashSet<string>(StringComparer.Ordinal)
    {
        VerifiedResolved, WorkaroundApplied, NotReproduced,
    };

    public static bool IsResolutionEligibleOutcome(string? outcome) =>
        outcome is not null && ResolutionEligibleOutcomes.Contains(outcome);

    public static bool HasExplicitVerification(string? cause, string? outcome) =>
        cause is not null && CauseStatuses.Contains(cause) && outcome is not null && OutcomeStatuses.Contains(outcome);

    public static readonly IReadOnlySet<string> PendingReasons = new HashSet<string>(StringComparer.Ordinal)
    {
        WaitingForParts, WaitingForEmployee, WaitingForExternalApproval, WaitingForVendor, FurtherCheckingNeeded,
    };

    public static TicketStatus ParseStatus(string? value) =>
        Enum.TryParse<TicketStatus>(value, ignoreCase: false, out var status) && Enum.IsDefined(status) ? status : TicketStatus.Unknown;

    // Status is text in the model; the view adds an icon, so it is never conveyed by colour alone.
    public static string Label(this TicketStatus status) => status switch
    {
        TicketStatus.Open => "Open",
        TicketStatus.Assigned => "Assigned",
        TicketStatus.InProgress => "In progress",
        TicketStatus.Resolved => "Resolved",
        TicketStatus.Closed => "Closed",
        _ => "Unknown",
    };

    public static string CauseStatusLabel(string? value) => value switch
    {
        ConfirmedCause => "Confirmed cause",
        CauseUnconfirmed => "Cause not confirmed",
        NotApplicable => "Not applicable — setup or maintenance",
        LegacyUnknown => LegacyUnrecordedLabel,
        _ => LegacyUnrecordedLabel,
    };

    public static string OutcomeStatusLabel(string? value) => value switch
    {
        VerifiedResolved => "Problem fixed",
        WorkaroundApplied => "Temporary workaround",
        NotReproduced => "Could not reproduce",
        Unresolved => "Still unresolved",
        LegacyUnknown => LegacyUnrecordedLabel,
        _ => LegacyUnrecordedLabel,
    };

    public static string PendingReasonLabel(string? value) => value switch
    {
        null or "" => "None",
        WaitingForParts => "Waiting for parts",
        WaitingForEmployee => "Waiting for employee",
        WaitingForExternalApproval => "Waiting for external approval",
        WaitingForVendor => "Waiting for vendor / MSP",
        FurtherCheckingNeeded => "Further checking needed",
        _ => value,
    };
}

/// <summary>Ticket as returned by the API. <see cref="ETag"/> is the quoted version to send back as If-Match.</summary>
public sealed record Ticket(
    Guid Id,
    Guid RequesterId,
    Guid ReportedBy,
    Guid? TechnicianId,
    string Title,
    string Description,
    string SourceChannel,
    TicketStatus Status,
    long Version,
    string Findings,
    int WorkCycle,
    Guid? VerifiedDiagnosisId,
    DateTimeOffset CreatedAt,
    string ETag,
    string? EquipmentReference = null,
    string? Location = null,
    string? Department = null,
    string? PendingReason = null,
    string? PendingNote = null)
{
    public string ShortId => Id.ToString("N")[..8];

    public string StatusText => Status.Label();

    public bool HasPending => !string.IsNullOrWhiteSpace(PendingReason);

    public string PendingReasonText => TicketPresentation.PendingReasonLabel(PendingReason);

    public bool HasContextMetadata =>
        !string.IsNullOrWhiteSpace(EquipmentReference)
        || !string.IsNullOrWhiteSpace(Location)
        || !string.IsNullOrWhiteSpace(Department);

    public string ContextSummary => string.Join("  ·  ", new[]
    {
        string.IsNullOrWhiteSpace(EquipmentReference) ? null : $"Equipment: {EquipmentReference}",
        string.IsNullOrWhiteSpace(Location) ? null : $"Location: {Location}",
        string.IsNullOrWhiteSpace(Department) ? null : $"Department: {Department}",
    }.Where(s => s is not null));
}

public sealed record TicketPage(IReadOnlyList<Ticket> Items, string? NextCursor);

/// <summary>Minimized Open unassigned ticket returned by GET /api/v1/tickets/unassigned (withholds description and requester).</summary>
public sealed record UnassignedTicketSummary(
    Guid Id,
    string Title,
    string SourceChannel,
    TicketStatus Status,
    DateTimeOffset CreatedAt,
    long Version,
    string? EquipmentReference,
    string? Location,
    string? Department)
{
    public string ShortId => Id.ToString("N")[..8];

    public string StatusText => Status.Label();

    public string ETag => $"\"{Version}\"";

    public string EquipmentDisplay => string.IsNullOrWhiteSpace(EquipmentReference) ? "—" : EquipmentReference;

    public string LocationDisplay => string.IsNullOrWhiteSpace(Location) ? "—" : Location;

    public string DepartmentDisplay => string.IsNullOrWhiteSpace(Department) ? "—" : Department;
}

public sealed record UnassignedTicketPage(IReadOnlyList<UnassignedTicketSummary> Items, string? NextCursor);

/// <summary>Attributed verified diagnosis/verification for the current work cycle, with evidence, cause status and outcome.</summary>
public sealed record Diagnosis(
    Guid Id,
    int WorkCycle,
    Guid VerifiedBy,
    string Text,
    string Evidence,
    DateTimeOffset At,
    string? CauseStatus = null,
    string? OutcomeStatus = null)
{
    public string CauseStatusLabel => TicketPresentation.CauseStatusLabel(CauseStatus);

    public string OutcomeStatusLabel => TicketPresentation.OutcomeStatusLabel(OutcomeStatus);

    public bool HasExplicitVerification => TicketPresentation.HasExplicitVerification(CauseStatus, OutcomeStatus);
}

/// <summary>Immutable audit entry. Work logs are entries with action <c>worklogs</c>.</summary>
public sealed record HistoryEntry(long Id, Guid ActorId, string Action, string? Text, DateTimeOffset At)
{
    public const string WorkLogAction = "worklogs";

    public bool IsWorkLog => Action == WorkLogAction;

    public string Actor => ActorId.ToString("N")[..8];

    /// <summary>Safe display text: free text only for work logs and findings; other actions show a label (no raw JSON).</summary>
    public string Summary => Action switch
    {
        WorkLogAction or "findings" => Text ?? string.Empty,
        "diagnosis" => FormatDiagnosisSummary(Text),
        "assign" => "Assigned to technician",
        "claim" => "Claimed by technician",
        "pending" => "Pending status updated",
        "start" => "Work started",
        "resolve" => "Resolved",
        "close" => "Closed by requester",
        "reopen" => "Reopened by requester",
        "create" => "Ticket created",
        _ => Action,
    };

    private static string FormatDiagnosisSummary(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return $"Diagnosis recorded · {TicketPresentation.LegacyUnrecordedLabel}";
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return $"Diagnosis recorded · {TicketPresentation.LegacyUnrecordedLabel}";
            }

            var cause = ReadStringProperty(doc.RootElement, "CauseStatus", "causeStatus");
            var outcome = ReadStringProperty(doc.RootElement, "OutcomeStatus", "outcomeStatus");
            return TicketPresentation.HasExplicitVerification(cause, outcome)
                ? $"Verification recorded · {TicketPresentation.CauseStatusLabel(cause)} · {TicketPresentation.OutcomeStatusLabel(outcome)}"
                : $"Diagnosis recorded · {TicketPresentation.CauseStatusLabel(cause)} · {TicketPresentation.OutcomeStatusLabel(outcome)}";
        }
        catch (System.Text.Json.JsonException)
        {
            return $"Diagnosis recorded · {TicketPresentation.LegacyUnrecordedLabel}";
        }
    }

    private static string? ReadStringProperty(System.Text.Json.JsonElement obj, string pascalName, string camelName)
    {
        if (obj.TryGetProperty(pascalName, out var prop) || obj.TryGetProperty(camelName, out prop))
        {
            return prop.ValueKind == System.Text.Json.JsonValueKind.String ? prop.GetString() : null;
        }

        return null;
    }
}

/// <summary>Everything the workspace needs for one ticket, read consistently by the API adapter.</summary>
/// <param name="DiagnosisWithheld">The server does not show this viewer the diagnosis, so null says nothing about whether one exists.</param>
public sealed record TicketDetail(Ticket Ticket, Diagnosis? VerifiedDiagnosis, IReadOnlyList<HistoryEntry> History, bool DiagnosisWithheld = false);
