namespace Goldtech.Desktop.Core.Models;

public enum TicketStatus { New, Assigned, InProgress, Resolved, Closed }

public enum TicketPriority { Low, Medium, High, Urgent }

public static class TicketPresentation
{
    // Text + glyph so status is never conveyed by color alone (FR-003).
    public static string Label(this TicketStatus status) => status switch
    {
        TicketStatus.New => "New",
        TicketStatus.Assigned => "Assigned",
        TicketStatus.InProgress => "In progress",
        TicketStatus.Resolved => "Resolved",
        TicketStatus.Closed => "Closed",
        _ => status.ToString(),
    };

    public static string Glyph(this TicketStatus status) => status switch
    {
        TicketStatus.New => "○",
        TicketStatus.Assigned => "◐",
        TicketStatus.InProgress => "▶",
        TicketStatus.Resolved => "✔",
        TicketStatus.Closed => "■",
        _ => "?",
    };

    public static string Glyph(this TicketPriority priority) => priority switch
    {
        TicketPriority.Low => "▽",
        TicketPriority.Medium => "◇",
        TicketPriority.High => "△",
        TicketPriority.Urgent => "▲",
        _ => "?",
    };
}

public sealed record TicketQuery(string? Search = null, TicketStatus? Status = null, TicketPriority? Priority = null);

public sealed record TicketSummary(
    string Id,
    string Title,
    TicketStatus Status,
    TicketPriority Priority,
    string? Assignee,
    DateTimeOffset UpdatedAt)
{
    public string StatusText => $"{Status.Glyph()} {Status.Label()}";

    public string PriorityText => $"{Priority.Glyph()} {Priority}";
}

public sealed record WorkLogEntry(string Id, string Author, DateTimeOffset At, string Text);

public sealed record HistoryEntry(DateTimeOffset At, string Actor, string Action);

/// <summary>
/// Server representation of a ticket. <see cref="ReportedProblem"/> is the original employee narrative and is never edited by the client.
/// <see cref="Version"/> is the opaque concurrency token (ETag) sent back as If-Match.
/// </summary>
public sealed record TicketDetail(
    string Id,
    string Title,
    TicketStatus Status,
    TicketPriority Priority,
    string ReportedProblem,
    string Findings,
    string VerifiedDiagnosis,
    string ResolutionSummary,
    string Version,
    IReadOnlyList<TicketStatus> AllowedTransitions,
    IReadOnlyList<WorkLogEntry> WorkLogs,
    IReadOnlyList<HistoryEntry> History);
