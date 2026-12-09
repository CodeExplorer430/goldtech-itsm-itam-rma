namespace Goldtech.Desktop.Core.Models;

/// <summary>Frozen /api/v1 ticket statuses (ADR-0007). Anything else maps to <see cref="Unknown"/> and is shown as text.</summary>
public enum TicketStatus { Unknown, Open, Assigned, InProgress, Resolved, Closed }

public static class TicketPresentation
{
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
    string ETag)
{
    public string ShortId => Id.ToString("N")[..8];

    public string StatusText => Status.Label();
}

public sealed record TicketPage(IReadOnlyList<Ticket> Items, string? NextCursor);

/// <summary>Attributed verified diagnosis for the current work cycle, with its evidence.</summary>
public sealed record Diagnosis(Guid Id, int WorkCycle, Guid VerifiedBy, string Text, string Evidence, DateTimeOffset At);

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
        "diagnosis" => "Verified diagnosis recorded",
        "assign" => "Assigned to technician",
        "start" => "Work started",
        "resolve" => "Resolved",
        "close" => "Closed by requester",
        "reopen" => "Reopened by requester",
        "create" => "Ticket created",
        _ => Action,
    };
}

/// <summary>Everything the workspace needs for one ticket, read consistently by the API adapter.</summary>
/// <param name="DiagnosisWithheld">The server does not show this viewer the diagnosis, so null says nothing about whether one exists.</param>
public sealed record TicketDetail(Ticket Ticket, Diagnosis? VerifiedDiagnosis, IReadOnlyList<HistoryEntry> History, bool DiagnosisWithheld = false);
