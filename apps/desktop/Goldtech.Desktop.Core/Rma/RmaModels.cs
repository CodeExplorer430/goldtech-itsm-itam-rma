using System.Text.Json;

namespace Goldtech.Desktop.Core.Rma;

// Shapes of the published product-service contract (docs/api/product-service.md, pinned OpenAPI snapshot). They describe
// CUSTOMER/retailer-owned products under RMA and deliberately share no type, key or field with Goldtech internal assets
// (ADR-0003): no asset tag, custody, component movement or internal asset history.

/// <summary>Server lifecycle state of a service case. A value this client does not know is <see cref="Unknown"/> and read-only.</summary>
public enum CaseStage { Unknown, Received, Assigned, Assessing, Assessed, Released }

/// <summary>
/// Technician RECOMMENDATION vocabulary: client presentation only, stored as the label inside the free-text server field
/// <c>disposition</c> (design assumption from Stitch D-T4 plus the backend's own example wording, to confirm with the business).
/// It is never a decision: approval, release, refund and replacement happen outside this application.
/// </summary>
public enum RecommendedDisposition { Repair, Swap, NoTroubleFound, OutOfWarranty, FurtherEvaluation }

/// <summary>Technician-entered bench result for one inspected area (design assumption, written into the findings text).</summary>
public enum FindingResult { NotTested, Pass, Fail }

public static class RmaPresentation
{
    public static string Label(this RecommendedDisposition value) => value switch
    {
        RecommendedDisposition.Repair => "Recommend repair",
        RecommendedDisposition.Swap => "Recommend unit swap",
        RecommendedDisposition.NoTroubleFound => "No trouble found",
        RecommendedDisposition.OutOfWarranty => "Out of warranty (technical observation)",
        RecommendedDisposition.FurtherEvaluation => "Further evaluation recommended",
        _ => "Unknown",
    };

    public static string Label(this FindingResult value) => value switch
    {
        FindingResult.Pass => "Pass",
        FindingResult.Fail => "Fail",
        _ => "Not tested",
    };

    public static string Label(this CaseStage value) => value switch
    {
        CaseStage.Received => "Received - waiting for assignment",
        CaseStage.Assigned => "Assigned - assessment not started",
        CaseStage.Assessing => "Technical assessment in progress",
        CaseStage.Assessed => "Technical assessment completed",
        CaseStage.Released => "Released (done in Web)",
        _ => "Unknown stage",
    };

    public static CaseStage ParseStage(string? status) => status switch
    {
        "Received" => CaseStage.Received,
        "Assigned" => CaseStage.Assigned,
        "Assessing" => CaseStage.Assessing,
        "Assessed" => CaseStage.Assessed,
        "Released" => CaseStage.Released,
        _ => CaseStage.Unknown,
    };

    public static string ActionLabel(string action) => action switch
    {
        "intake" => "Received (intake in Web)",
        "assign" => "Assigned to a technician",
        "reassign" => "Reassigned to another technician",
        "start" => "Assessment started",
        "assessment" => "Assessment saved (revision)",
        "complete" => "Assessment completed",
        "release" => "Released (done in Web)",
        _ => action,
    };
}

/// <summary>Customer or retailer product registered by Web intake. Read-only in WPF.</summary>
public sealed record CustomerProduct(Guid Id, string CustomerReference, string Model, string SerialNumber);

/// <summary>
/// One service case as the server returns it (case, product and RMA record merged). <see cref="ETag"/> is the quoted version
/// to send back as If-Match. Release references are intentionally not mapped: WPF never shows or edits them.
/// </summary>
public sealed record RmaCase(
    Guid CaseId,
    long Number,
    string Reference,
    Guid IntakeBy,
    DateTimeOffset ReceivedAt,
    Guid? TechnicianId,
    CaseStage Stage,
    string ReportedIssue,
    string IntakeCondition,
    string Findings,
    string Disposition,
    string Evidence,
    CustomerProduct Product,
    DateTimeOffset? ReleasedAt,
    long Version,
    string ETag,
    bool AssessmentReconfirmationRequired = false)
{
    /// <summary>True once the server holds nonblank findings, disposition and evidence (what completion requires).</summary>
    public bool HasSavedAssessment =>
        !string.IsNullOrWhiteSpace(Findings) && !string.IsNullOrWhiteSpace(Disposition) && !string.IsNullOrWhiteSpace(Evidence);

    public AssessmentText SavedText => new(Findings, Disposition, Evidence);
}

/// <summary>List row for the case picker.</summary>
public sealed record RmaCaseSummary(Guid CaseId, long Number, string Reference, string Model, string SerialNumber, CaseStage Stage)
{
    public static RmaCaseSummary From(RmaCase c) => new(c.CaseId, c.Number, c.Reference, c.Product.Model, c.Product.SerialNumber, c.Stage);

    public string StageText => Stage.Label();
}

/// <summary>Cases visible to the signed-in user (oldest first). <see cref="IsTruncated"/> when the bounded paging stopped early.</summary>
public sealed record RmaCaseList(IReadOnlyList<RmaCase> Items, bool IsTruncated);

/// <summary>Immutable server event for a case. <see cref="Summary"/> is a short, plain-text excerpt derived from the event detail.</summary>
public sealed record ServiceHistoryEntry(long Id, Guid Actor, string Action, string Status, string? Summary, DateTimeOffset At)
{
    public string ActionText => RmaPresentation.ActionLabel(Action);

    public string ActorText => "user " + Actor.ToString("N")[..8];
}

/// <summary>Event history (oldest first). <see cref="IsTruncated"/> when the bounded paging stopped early.</summary>
public sealed record ServiceHistory(IReadOnlyList<ServiceHistoryEntry> Entries, bool IsTruncated);

/// <summary>One bench inspection row as the technician sees it. It is stored as a line of the findings text (see <see cref="AssessmentTextCodec"/>).</summary>
public sealed record InspectionFinding(string Area, string Observation, FindingResult Result);

/// <summary>Server report source: the persisted case. Signature fields are never carried: they are signed on paper outside the app.</summary>
public sealed record RmaReportData(RmaCase Record, bool IsDraft);

/// <summary>
/// Body of "save assessment". The three plain-text fields the server stores (findings and evidence up to 10000 characters,
/// disposition up to 200). There is intentionally no stage, approval, release or final flag.
/// </summary>
public sealed record AssessmentText(string Findings, string Disposition, string Evidence)
{
    /// <summary>Canonical text used for idempotent retries.</summary>
    public string Signature() => $"{Findings}\u001f{Disposition}\u001f{Evidence}";
}

public static class HistoryPresentation
{
    private const int MaxSummary = 200;

    /// <summary>
    /// Short excerpt of an event detail for display: the saved disposition for an assessment revision, nothing for other
    /// actions (their detail is a copy of the request or of text already shown elsewhere). Never throws on odd input.
    /// </summary>
    public static string? Summarize(string action, string? detail)
    {
        if (action != "assessment" || string.IsNullOrWhiteSpace(detail))
        {
            return null;
        }

        try
        {
            // The server writes the event detail as the serialised command; property-name casing is not part of any contract.
            using var doc = JsonDocument.Parse(detail);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in doc.RootElement.EnumerateObject())
                {
                    if (string.Equals(property.Name, "disposition", StringComparison.OrdinalIgnoreCase)
                        && property.Value.ValueKind == JsonValueKind.String
                        && property.Value.GetString() is { Length: > 0 } text)
                    {
                        return text.Length <= MaxSummary ? text : text[..MaxSummary];
                    }
                }
            }
        }
        catch (JsonException)
        {
            // detail is informational only
        }

        return null;
    }
}
