using System.Globalization;
using System.Text;

namespace Goldtech.Desktop.Core.Rma;

public sealed record ReportLine(string Label, string Value);

public sealed record ReportSection(string Heading, IReadOnlyList<ReportLine> Lines);

/// <summary>A paper signature block. Name, signature and date are always blank: they are completed by hand outside the app.</summary>
public sealed record SignatureField(string Role)
{
    public string Name => string.Empty;

    public string Signature => string.Empty;

    public string Date => string.Empty;
}

/// <summary>Printable technical service report (SPEC-004 FR-008). Rendering-neutral: the WPF view turns it into a FlowDocument.</summary>
public sealed record ServiceReport(string Title, string? Watermark, IReadOnlyList<ReportSection> Sections, IReadOnlyList<SignatureField> Signatures)
{
    public bool IsDraft => Watermark is not null;

    public string ToPlainText()
    {
        var text = new StringBuilder();
        text.AppendLine(Title);
        if (Watermark is not null)
        {
            text.AppendLine($"*** {Watermark} ***");
        }

        foreach (var section in Sections)
        {
            text.AppendLine().AppendLine(section.Heading);
            foreach (var line in section.Lines)
            {
                text.AppendLine($"  {line.Label}: {line.Value}");
            }
        }

        text.AppendLine().AppendLine(ServiceReportBuilder.SignatureHeading);
        foreach (var field in Signatures)
        {
            text.AppendLine($"  {field.Role}");
            text.AppendLine($"    Name: ______________________  Signature: ______________________  Date: ____________");
        }

        return text.ToString();
    }
}

/// <summary>
/// Deterministic, pure report builder over the STORED assessment (never unsaved edits). It reads no clock, invents no value
/// ("Not recorded" when absent), adds no AI text, pre-fills no signature and states that the disposition is a recommendation.
/// </summary>
public static class ServiceReportBuilder
{
    public const string NotRecorded = "Not recorded";
    public const string DraftWatermark = "DRAFT - technical evaluation not completed - not a final record";
    public const string SignatureHeading = "Paper signatures (completed by hand, outside the application)";
    public const string RecommendationNotice =
        "Technician recommendation only. Approval, release, return, refund or replacement are decided outside this application by the Web RMA custodian.";

    public static ServiceReport Build(RmaAssessment assessment)
    {
        ArgumentNullException.ThrowIfNull(assessment);
        var p = assessment.Product;
        var sections = new List<ReportSection>
        {
            new("Service case", [
                new("RMA reference", Value(assessment.Reference)),
                new("Stage", assessment.Stage.Label()),
                new("Record version", assessment.Version.ToString(CultureInfo.InvariantCulture)),
            ]),
            new("Customer product (externally owned; not a Goldtech asset)", [
                new("Customer / retailer reference", Value(p.CustomerOrRetailerReference)),
                new("Product model", Value(p.ProductModel)),
                new("Serial number", Value(p.SerialNumber)),
                new("Intake date", Date(p.IntakeDate)),
                new("Package contents", p.PackageContents.Count == 0 ? NotRecorded : string.Join(", ", p.PackageContents)),
                new("Customer-reported defect (verbatim)", Value(p.ReportedDefect)),
            ]),
            new("Bench inspection findings", assessment.Findings.Count == 0
                ? [new("Findings", NotRecorded)]
                : assessment.Findings.Select((f, i) => new ReportLine($"{i + 1}. {f.Area}", $"{f.Observation} - {f.Result.Label()}")).ToList()),
            new("Diagnosis", [new("Technician diagnosis", Value(assessment.Diagnosis))]),
            new("Repair and diagnostic actions", assessment.RepairActions.Count == 0
                ? [new("Actions", NotRecorded)]
                : assessment.RepairActions.Select(a => new ReportLine(
                    $"{Date(a.At)} by {Actor(a.Actor)}",
                    $"{a.Description}; parts: {Value(a.PartsUsed)}; minutes: {(a.MinutesSpent is { } m ? m.ToString(CultureInfo.InvariantCulture) : NotRecorded)}")).ToList()),
            new("Disposition recommendation", assessment.Recommendation is { } r
                ? [
                    new("Recommended disposition", r.Disposition.Label()),
                    new("Notes", Value(r.Notes)),
                    new("Recorded", $"{Date(r.RecordedAt)} by {Actor(r.RecommendedBy)}"),
                    new("Status", RecommendationNotice),
                ]
                : [new("Recommended disposition", NotRecorded), new("Status", RecommendationNotice)]),
        };

        return new ServiceReport(
            "Technical service report - customer product RMA",
            assessment.IsCompleted ? null : DraftWatermark,
            sections,
            [new SignatureField("Technician"), new SignatureField("RMA custodian / approver")]);
    }

    private static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? NotRecorded : value;

    private static string Date(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string Actor(Guid id) => "user " + id.ToString("N")[..8];
}
