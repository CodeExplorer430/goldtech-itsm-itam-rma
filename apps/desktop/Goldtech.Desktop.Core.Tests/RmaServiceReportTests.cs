using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Printable technical service report (SPEC-004 FR-008, AC-D). Pure builder over synthetic records.
[Trait("Kind", "Mock")]
public class RmaServiceReportTests
{
    private static readonly DateTimeOffset At = new(2026, 10, 2, 9, 30, 0, TimeSpan.FromHours(8));
    private static readonly Guid Tech = new("d4e5f6a7-0000-4000-8000-0000000000a1");

    private static RmaAssessment Sample(AssessmentStage stage = AssessmentStage.Open, DispositionRecommendation? recommendation = null) => new(
        Guid.Empty,
        "RMA-TEST-0042",
        new CustomerProductRegistration("RET-TEST-42", "Example dock X-1 (synthetic)", "SYN-DCK-000042", "No video output.", ["Unit", "Power brick"], At),
        stage,
        [new InspectionFinding("Video port", "No signal on test display", FindingResult.Fail)],
        "Failed display controller (synthetic).",
        recommendation ?? new DispositionRecommendation(RecommendedDisposition.Swap, "Synthetic.", Tech, At),
        [new RepairAction(7, Tech, "Reflowed connector", string.Empty, null, At)],
        [],
        3,
        "\"3\"");

    private static string Value(ServiceReport report, string label) =>
        report.Sections.SelectMany(s => s.Lines).Single(l => l.Label == label).Value;

    [Fact]
    public void Open_evaluation_prints_with_a_draft_watermark_and_completed_without()
    {
        var draft = ServiceReportBuilder.Build(Sample());
        var final = ServiceReportBuilder.Build(Sample(AssessmentStage.Completed));

        Assert.True(draft.IsDraft);
        Assert.Contains(ServiceReportBuilder.DraftWatermark, draft.ToPlainText());
        Assert.False(final.IsDraft);
        Assert.DoesNotContain("DRAFT", final.ToPlainText());
    }

    [Fact]
    public void Signature_fields_are_present_and_blank()
    {
        var report = ServiceReportBuilder.Build(Sample(AssessmentStage.Completed));

        Assert.Equal(["Technician", "RMA custodian / approver"], report.Signatures.Select(s => s.Role));
        Assert.All(report.Signatures, s => Assert.True(s.Name.Length == 0 && s.Signature.Length == 0 && s.Date.Length == 0));
        Assert.Contains("Name: ______", report.ToPlainText());
        Assert.Contains(ServiceReportBuilder.SignatureHeading, report.ToPlainText());
    }

    [Fact]
    public void Stored_fields_are_printed_as_stored_and_absent_values_are_never_invented()
    {
        var report = ServiceReportBuilder.Build(Sample());

        Assert.Equal("SYN-DCK-000042", Value(report, "Serial number"));
        Assert.Equal("No video output.", Value(report, "Customer-reported defect (verbatim)"));
        Assert.Equal("Unit, Power brick", Value(report, "Package contents"));
        Assert.Equal("2026-10-02 01:30 UTC", Value(report, "Intake date"));
        Assert.Equal("No signal on test display - Fail", Value(report, "1. Video port"));
        Assert.Equal("Recommend unit swap", Value(report, "Recommended disposition"));
        Assert.Contains("parts: Not recorded; minutes: Not recorded", report.ToPlainText());
    }

    [Fact]
    public void Empty_assessment_reports_not_recorded_instead_of_defaults()
    {
        var empty = Sample() with { Findings = [], Diagnosis = " ", Recommendation = null, RepairActions = [] };

        var report = ServiceReportBuilder.Build(empty);

        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(report, "Findings"));
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(report, "Technician diagnosis"));
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(report, "Recommended disposition"));
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(report, "Actions"));
    }

    [Fact]
    public void Output_is_deterministic_and_contains_no_ai_hash_or_digital_signature_text()
    {
        var a = ServiceReportBuilder.Build(Sample()).ToPlainText();
        var b = ServiceReportBuilder.Build(Sample()).ToPlainText();

        Assert.Equal(a, b);
        foreach (var banned in new[] { " AI ", "generated", "hash", "signed", "cryptograph", "approved" })
        {
            Assert.DoesNotContain(banned, a, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("not a Goldtech asset", a);
    }

    [Fact]
    public async Task View_model_report_reflects_the_saved_record_not_unsaved_edits()
    {
        var vm = await OpenAsync(new DemoRmaAssessmentApi(), DemoRmaAssessmentApi.OpenCaseId);
        FillDraft(vm);

        var report = vm.Report!;

        Assert.True(vm.IsDraftDirty);
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(report, "Technician diagnosis"));
        Assert.DoesNotContain("Worn micro switch", report.ToPlainText());
    }
}
