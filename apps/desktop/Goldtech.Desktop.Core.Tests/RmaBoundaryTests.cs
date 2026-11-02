using System.Reflection;
using System.Windows.Input;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Platform and ownership boundaries for the RMA module (ADR-0002, ADR-0003, SPEC-004 AC-A/AC-E). Synthetic, no network.
[Trait("Kind", "Mock")]
public class RmaBoundaryTests
{
    private static readonly string[] ForbiddenVerbs =
        ["approve", "release", "return", "refund", "replace", "dispatch", "register", "intake", "final", "sign", "ship"];

    private static readonly Type[] RmaModelTypes =
    [
        typeof(RmaAssessment), typeof(CustomerProductRegistration), typeof(RmaCaseSummary), typeof(InspectionFinding),
        typeof(DispositionRecommendation), typeof(RepairAction), typeof(ServiceHistoryEntry), typeof(AssessmentDraft), typeof(RepairActionInput),
    ];

    [Fact]
    public void Port_offers_no_intake_release_approval_refund_or_replacement_operation()
    {
        var names = typeof(IRmaAssessmentApi).GetMethods().Select(m => m.Name.ToLowerInvariant()).ToList();

        Assert.Equal(5, names.Count);
        Assert.All(names, n => Assert.DoesNotContain(ForbiddenVerbs, v => n.Contains(v, StringComparison.Ordinal)));
    }

    [Fact]
    public void Draft_body_cannot_carry_a_stage_approval_or_final_flag()
    {
        var props = typeof(AssessmentDraft).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Order().ToArray();

        Assert.Equal(["Diagnosis", "Disposition", "Findings", "RecommendationNotes"], props);
    }

    [Fact]
    public void Stored_recommendation_has_no_approval_or_finality_field()
    {
        var props = typeof(DispositionRecommendation).GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();

        Assert.DoesNotContain(props, p => p.Contains("approv", StringComparison.Ordinal) || p.Contains("final", StringComparison.Ordinal) || p.Contains("status", StringComparison.Ordinal));
        Assert.All(Enum.GetNames<RecommendedDisposition>(), n => Assert.DoesNotContain(ForbiddenVerbs, v => n.Contains(v, StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData(typeof(RmaAssessmentViewModel))]
    [InlineData(typeof(RmaWorkbenchViewModel))]
    public void View_models_expose_no_approval_release_or_final_command(Type viewModel)
    {
        var commands = viewModel.GetProperties().Where(p => typeof(ICommand).IsAssignableFrom(p.PropertyType)).Select(p => p.Name.ToLowerInvariant()).ToList();

        Assert.NotEmpty(commands);
        Assert.All(commands, c => Assert.DoesNotContain(ForbiddenVerbs, v => c.Contains(v, StringComparison.Ordinal)));
    }

    [Fact]
    public void Customer_product_types_are_separate_from_internal_asset_and_ticket_models()
    {
        foreach (var type in RmaModelTypes)
        {
            Assert.Equal("Goldtech.Desktop.Core.Rma", type.Namespace);
            foreach (var prop in type.GetProperties())
            {
                var name = prop.Name.ToLowerInvariant();
                Assert.False(name.Contains("asset", StringComparison.Ordinal) || name.Contains("custod", StringComparison.Ordinal) || (name.EndsWith("tag", StringComparison.Ordinal) && name != "etag"), $"{type.Name}.{prop.Name}");
                Assert.NotEqual("Goldtech.Desktop.Core.Models", prop.PropertyType.Namespace);
            }
        }
    }

    [Fact]
    public async Task Completing_the_evaluation_keeps_the_disposition_a_recommendation()
    {
        var demo = new DemoRmaAssessmentApi();
        var vm = await OpenAsync(demo, DemoRmaAssessmentApi.OpenCaseId);
        FillDraft(vm);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.CompleteEvaluationCommand.ExecuteAsync(null);

        var report = vm.Report!;
        var disposition = report.Sections.Single(s => s.Heading == "Disposition recommendation");

        Assert.True(vm.IsCompleted);
        Assert.Contains(disposition.Lines, l => l.Value == ServiceReportBuilder.RecommendationNotice);
        Assert.DoesNotContain("approved", report.ToPlainText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Real_mode_is_unavailable_with_the_existing_reason_and_no_content()
    {
        var module = RmaAssessmentModule.Create(demo: false);

        Assert.Equal(ModuleKind.Rma, module.Kind);
        Assert.Equal(CapabilityState.Unavailable, module.Capability.State);
        Assert.Equal("The backend has not published RMA assessment endpoints yet (contract request: issue 9).", module.Capability.Reason);
        Assert.IsType<UnavailableModuleViewModel>(module.Content);
    }

    [Fact]
    public void Demo_mode_is_explicitly_labelled_demo_content()
    {
        var module = RmaAssessmentModule.Create(demo: true);

        Assert.Equal(CapabilityState.Demo, module.Capability.State);
        var root = Assert.IsType<RmaWorkbenchViewModel>(module.Content);
        Assert.True(root.IsDemo);
        Assert.Contains("DEMO", root.Notice);
        Assert.Contains("not published", module.Capability.Reason);
    }
}
