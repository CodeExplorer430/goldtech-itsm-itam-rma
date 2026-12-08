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
/// Deterministic, pure report builder over the server's report data (the persisted case; never unsaved edits). It reads no
/// clock, invents no value ("Not recorded" when absent), adds no AI text, pre-fills no signature (signature fields from the
/// server, if any, are ignored: signing happens on paper) and states that the disposition is a recommendation. The watermark
/// follows the server's <c>isDraft</c>.
/// </summary>
public static class ServiceReportBuilder
{
    public const string NotRecorded = "Not recorded";
    public const string DraftWatermark = "DRAFT - technical evaluation not completed - not a final record";
    public const string SignatureHeading = "Paper signatures (completed by hand, outside the application)";
    public const string RecommendationNotice =
        "Technician recommendation only. Approval, release, return, refund or replacement are decided outside this application by Web staff.";

    public static ServiceReport Build(RmaReportData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var c = data.Record;
        var p = c.Product;
        var sections = new List<ReportSection>
        {
            new("Service case", [
                new("RMA reference", Value(c.Reference)),
                new("Case number", c.Number.ToString(CultureInfo.InvariantCulture)),
                new("Stage", c.Stage.Label()),
                new("Record version", c.Version.ToString(CultureInfo.InvariantCulture)),
                new("Received", Date(c.ReceivedAt)),
                new("Assigned technician", c.TechnicianId is { } t ? Actor(t) : NotRecorded),
            ]),
            new("Customer product (externally owned; not a Goldtech asset)", [
                new("Customer / retailer reference", Value(p.CustomerReference)),
                new("Product model", Value(p.Model)),
                new("Serial number", Value(p.SerialNumber)),
                new("Customer-reported issue (verbatim)", Value(c.ReportedIssue)),
                new("Condition at intake (verbatim)", Value(c.IntakeCondition)),
            ]),
            new("Technician findings (as saved)", [new("Findings", Value(c.Findings))]),
            new("Repair and diagnostic evidence (as saved)", [new("Evidence", Value(c.Evidence))]),
            new("Disposition recommendation", [
                new("Recommended disposition", Value(c.Disposition)),
                new("Status", RecommendationNotice),
            ]),
        };

        return new ServiceReport(
            "Technical service report - customer product RMA",
            data.IsDraft ? DraftWatermark : null,
            sections,
            [new SignatureField("Technician"), new SignatureField("RMA custodian / approver")]);
    }

    private static string Value(string? value) => string.IsNullOrWhiteSpace(value) ? NotRecorded : value;

    private static string Date(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string Actor(Guid id) => "user " + id.ToString("N")[..8];
}
