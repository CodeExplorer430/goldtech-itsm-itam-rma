namespace Goldtech.Desktop.Core.Rma;

// PROPOSED (issue #9), not published. These shapes mirror SPEC-004 and must be reconciled with the backend contract before
// an HTTP adapter exists. They describe CUSTOMER/retailer-owned products under RMA and deliberately share no type, key or
// field with Goldtech internal assets (ADR-0003): no asset tag, custody, component movement or internal asset history.

/// <summary>Server-defined stage of the technical evaluation. Unknown values are shown as text, never guessed.</summary>
public enum AssessmentStage { Unknown, Open, Completed }

/// <summary>
/// Technician RECOMMENDATION vocabulary (design assumption from Stitch D-T4, to confirm with the business and the API).
/// It is never a decision: approval, release, refund and replacement happen outside this application.
/// </summary>
public enum RecommendedDisposition { Repair, Swap, NoTroubleFound, OutOfWarranty }

/// <summary>Technician-entered bench result for one inspected area (design assumption, see SPEC-004 question 3).</summary>
public enum FindingResult { NotTested, Pass, Fail }

public static class RmaPresentation
{
    public static string Label(this RecommendedDisposition value) => value switch
    {
        RecommendedDisposition.Repair => "Recommend repair",
        RecommendedDisposition.Swap => "Recommend unit swap",
        RecommendedDisposition.NoTroubleFound => "No trouble found",
        RecommendedDisposition.OutOfWarranty => "Out of warranty (technical observation)",
        _ => "Unknown",
    };

    public static string Label(this FindingResult value) => value switch
    {
        FindingResult.Pass => "Pass",
        FindingResult.Fail => "Fail",
        _ => "Not tested",
    };

    public static string Label(this AssessmentStage value) => value switch
    {
        AssessmentStage.Open => "Technical evaluation open",
        AssessmentStage.Completed => "Technical evaluation completed",
        _ => "Unknown stage",
    };
}

/// <summary>Search hit for a registered customer product service case (read-only).</summary>
public sealed record RmaCaseSummary(Guid CaseId, string Reference, string ProductModel, string SerialNumber, AssessmentStage Stage);

/// <summary>Intake registration captured by Web. Read-only in WPF; the workbench never edits or creates it.</summary>
public sealed record CustomerProductRegistration(
    string CustomerOrRetailerReference,
    string ProductModel,
    string SerialNumber,
    string ReportedDefect,
    IReadOnlyList<string> PackageContents,
    DateTimeOffset IntakeDate);

public sealed record InspectionFinding(string Area, string Observation, FindingResult Result);

/// <summary>Stored technician recommendation, attributed by the server. It carries no approval or finality field by design.</summary>
public sealed record DispositionRecommendation(RecommendedDisposition Disposition, string Notes, Guid RecommendedBy, DateTimeOffset RecordedAt);

/// <summary>Append-only repair/diagnostic action, attributed by the server.</summary>
public sealed record RepairAction(long Id, Guid Actor, string Description, string PartsUsed, int? MinutesSpent, DateTimeOffset At);

/// <summary>Append-only technical status history entry, attributed by the server.</summary>
public sealed record ServiceHistoryEntry(long Id, Guid Actor, string Action, string? Summary, DateTimeOffset At);

/// <summary>Assessment as returned by the (proposed) API. <see cref="ETag"/> is the quoted version to send back as If-Match.</summary>
public sealed record RmaAssessment(
    Guid CaseId,
    string Reference,
    CustomerProductRegistration Product,
    AssessmentStage Stage,
    IReadOnlyList<InspectionFinding> Findings,
    string Diagnosis,
    DispositionRecommendation? Recommendation,
    IReadOnlyList<RepairAction> RepairActions,
    IReadOnlyList<ServiceHistoryEntry> History,
    long Version,
    string ETag)
{
    public bool IsCompleted => Stage == AssessmentStage.Completed;
}

/// <summary>
/// Body of "save assessment draft". Only technician-authored technical content: there is intentionally no stage, approval,
/// release, refund or final flag. The server records it as a recommendation with attribution.
/// </summary>
public sealed record AssessmentDraft(IReadOnlyList<InspectionFinding> Findings, string Diagnosis, RecommendedDisposition? Disposition, string RecommendationNotes)
{
    public const int MaxNotesLength = 500; // design assumption (D-T4), to confirm

    public static AssessmentDraft From(RmaAssessment assessment) =>
        new(assessment.Findings, assessment.Diagnosis, assessment.Recommendation?.Disposition, assessment.Recommendation?.Notes ?? string.Empty);

    /// <summary>Canonical text used for dirty detection and idempotent retries.</summary>
    public string Signature() =>
        string.Join("\u001f", Findings.Select(f => $"{f.Area}\u001e{f.Observation}\u001e{f.Result}"))
        + "\u001d" + Diagnosis + "\u001d" + Disposition + "\u001d" + RecommendationNotes;
}

/// <summary>Body of "record repair action" (append-only).</summary>
public sealed record RepairActionInput(string Description, string PartsUsed, int? MinutesSpent);
