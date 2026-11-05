using System.Text.RegularExpressions;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Printable technical service report (SPEC-004 FR-008, AC-D), built from the server report data. Pure builder, synthetic records.
[Trait("Kind", "Mock")]
public class RmaServiceReportTests
{
    private static ServiceReport Build(CaseStage stage = CaseStage.Assessing, bool? isDraft = null, RmaCase? record = null) =>
        ServiceReportBuilder.Build(new RmaReportData(record ?? SampleCase(stage), isDraft ?? stage is not (CaseStage.Assessed or CaseStage.Released)));

    private static string Value(ServiceReport report, string label) =>
        report.Sections.SelectMany(s => s.Lines).Single(l => l.Label == label).Value;

    [Fact]
    public void The_watermark_follows_the_server_draft_flag_not_the_stage_text()
    {
        var draft = Build(CaseStage.Assessing);
        var final = Build(CaseStage.Assessed);
        var contradicting = Build(CaseStage.Assessed, isDraft: true);

        Assert.True(draft.IsDraft);
        Assert.Contains(ServiceReportBuilder.DraftWatermark, draft.ToPlainText());
        Assert.False(final.IsDraft);
        Assert.DoesNotContain("DRAFT", final.ToPlainText());
        Assert.True(contradicting.IsDraft);
    }

    [Fact]
    public void Signature_fields_are_present_and_blank()
    {
        var report = Build(CaseStage.Assessed);

        Assert.Equal(["Technician", "RMA custodian / approver"], report.Signatures.Select(s => s.Role));
        Assert.All(report.Signatures, s => Assert.True(s.Name.Length == 0 && s.Signature.Length == 0 && s.Date.Length == 0));
        Assert.Contains("Name: ______", report.ToPlainText());
        Assert.Contains(ServiceReportBuilder.SignatureHeading, report.ToPlainText());
    }

    [Fact]
    public void Stored_fields_are_printed_as_stored_and_absent_values_are_never_invented()
    {
        var report = Build();

        Assert.Equal("SYN-DCK-000042", Value(report, "Serial number"));
        Assert.Equal("No video output.", Value(report, "Customer-reported issue (verbatim)"));
        Assert.Equal("Scratches on the casing.", Value(report, "Condition at intake (verbatim)"));
        Assert.Equal("2026-10-02 01:30 UTC", Value(report, "Received"));
        Assert.Equal("GT-RMA-000042", Value(report, "RMA reference"));
        Assert.Equal("Recommend unit swap - Synthetic.", Value(report, "Recommended disposition"));
        Assert.Contains("1. [FAIL] Video port | No signal on test display", Value(report, "Findings"));
        Assert.Contains("Reflowed connector; parts: none", Value(report, "Evidence"));

        var empty = Build(record: SampleCase() with { Findings = " ", Disposition = string.Empty, Evidence = string.Empty, TechnicianId = null });
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(empty, "Findings"));
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(empty, "Recommended disposition"));
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(empty, "Evidence"));
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(empty, "Assigned technician"));
    }

    [Fact]
    public void Text_not_in_the_structured_format_is_printed_unchanged()
    {
        var report = Build(record: SampleCase(findings: "Free text from Web.\nSecond line.", disposition: "Anything the server stored", evidence: "- raw"));

        Assert.Equal("Free text from Web.\nSecond line.", Value(report, "Findings"));
        Assert.Equal("Anything the server stored", Value(report, "Recommended disposition"));
    }

    [Fact]
    public void Output_is_deterministic_and_contains_no_ai_hash_or_digital_signature_text()
    {
        var a = Build().ToPlainText();
        var b = Build().ToPlainText();

        Assert.Equal(a, b);
        foreach (var banned in new[] { " AI ", "generated", "hash", @"\bsigned\b", "cryptograph", "approved" })
        {
            Assert.False(Regex.IsMatch(a, banned, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), banned);
        }

        Assert.Contains("not a Goldtech asset", a);
        Assert.Contains(ServiceReportBuilder.RecommendationNotice, a);
    }

    [Fact]
    public async Task View_model_report_is_the_servers_saved_record_not_unsaved_edits()
    {
        var vm = await OpenAssessingAsync(new DemoRmaAssessmentApi(), DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);

        var report = vm.Report!;

        Assert.True(vm.IsDraftDirty);
        Assert.Equal(ServiceReportBuilder.NotRecorded, Value(report, "Findings"));
        Assert.DoesNotContain("Worn micro switch", report.ToPlainText());
    }
}
