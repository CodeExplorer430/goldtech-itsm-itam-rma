using System.Reflection;
using System.Windows.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Platform and ownership boundaries for the RMA module (ADR-0002, ADR-0003, SPEC-004 AC-A/AC-E) and the module factory contract.
[Trait("Kind", "Mock")]
public class RmaBoundaryTests
{
    private static readonly string[] ForbiddenVerbs =
        ["approve", "release", "return", "refund", "replace", "dispatch", "register", "intake", "final", "sign", "ship", "assign"];

    private static readonly Type[] RmaModelTypes =
    [
        typeof(RmaCase), typeof(CustomerProduct), typeof(RmaCaseSummary), typeof(RmaCaseList), typeof(InspectionFinding),
        typeof(ServiceHistoryEntry), typeof(ServiceHistory), typeof(RmaReportData), typeof(AssessmentText),
    ];

    [Fact]
    public void Port_offers_only_list_get_history_report_start_save_and_complete()
    {
        var names = typeof(IRmaAssessmentApi).GetMethods().Select(m => m.Name).Order().ToArray();

        Assert.Equal(
            ["CompleteAssessmentAsync", "GetCaseAsync", "GetHistoryAsync", "GetReportAsync", "ListCasesAsync", "SaveAssessmentAsync", "StartAssessmentAsync"],
            names);
        Assert.All(names, n => Assert.DoesNotContain(ForbiddenVerbs, v => n.Contains(v, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void The_http_adapter_adds_no_public_operation_beyond_the_port()
    {
        var port = typeof(IRmaAssessmentApi).GetMethods().Select(m => m.Name).ToHashSet();
        var adapter = typeof(HttpRmaAssessmentApi).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name);

        Assert.All(adapter, n => Assert.Contains(n, port));
    }

    [Fact]
    public void Save_body_carries_only_the_three_text_fields_and_no_stage_approval_or_final_flag()
    {
        var props = typeof(AssessmentText).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Order().ToArray();

        Assert.Equal(["Disposition", "Evidence", "Findings"], props);
    }

    [Fact]
    public void Recommendation_vocabulary_has_no_approval_release_or_refund_word()
    {
        Assert.All(Enum.GetNames<RecommendedDisposition>(), n => Assert.DoesNotContain(ForbiddenVerbs, v => n.Contains(v, StringComparison.OrdinalIgnoreCase)));
        Assert.All(Enum.GetValues<RecommendedDisposition>(), d => Assert.DoesNotContain("approv", d.Label(), StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(typeof(RmaAssessmentViewModel))]
    [InlineData(typeof(RmaWorkbenchViewModel))]
    public void View_models_expose_no_assign_approval_release_or_final_command(Type viewModel)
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
    public void Release_fields_of_the_rma_record_are_not_carried_into_the_wpf_model()
    {
        var names = typeof(RmaCase).GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();

        Assert.DoesNotContain(names, n => n.Contains("recipient", StringComparison.Ordinal) || n.Contains("approval", StringComparison.Ordinal) || n.Contains("releasedby", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Completing_the_evaluation_keeps_the_disposition_a_recommendation()
    {
        var vm = await OpenAssessingAsync(new DemoRmaAssessmentApi(), DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        await vm.CompleteEvaluationCommand.ExecuteAsync(null);

        var report = vm.Report!;
        var disposition = report.Sections.Single(s => s.Heading == "Disposition recommendation");

        Assert.Equal(CaseStage.Assessed, vm.Stage);
        Assert.Contains(disposition.Lines, l => l.Value == ServiceReportBuilder.RecommendationNotice);
        Assert.DoesNotContain("approved", report.ToPlainText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Real_mode_without_an_api_client_is_unavailable_and_never_demo()
    {
        var module = RmaAssessmentModule.Create(demo: false, new SessionState(), http: null);

        Assert.Equal(ModuleKind.Rma, module.Kind);
        Assert.Equal(CapabilityState.Unavailable, module.Capability.State);
        Assert.Equal("API client not configured", module.Capability.Reason);
        Assert.IsType<UnavailableModuleViewModel>(module.Content);
    }

    [Fact]
    public void Real_mode_with_an_api_client_is_available_and_wired_to_the_http_adapter_only()
    {
        using var http = StubHandler.Client(new StubHandler(_ => throw new HttpRequestException("offline")));

        var module = RmaAssessmentModule.Create(demo: false, new SessionState(), http);

        Assert.Equal(CapabilityState.Available, module.Capability.State);
        Assert.Equal(string.Empty, module.Capability.Reason);
        var root = Assert.IsType<RmaWorkbenchViewModel>(module.Content);
        Assert.False(root.IsDemo);
        Assert.Equal(string.Empty, root.Notice);
        Assert.IsType<HttpRmaAssessmentApi>(ApiOf(root));
        Assert.IsType<HttpRmaAssessmentApi>(ApiOf(root.Assessment));
        Assert.IsAssignableFrom<IModuleReset>(root);
    }

    [Fact]
    public async Task A_failing_real_adapter_shows_an_error_and_never_demo_cases()
    {
        using var http = StubHandler.Client(new StubHandler(_ => throw new HttpRequestException("offline")));
        var root = (RmaWorkbenchViewModel)RmaAssessmentModule.Create(demo: false, TestSupport.SignedInTechnician(), http).Content;

        await root.RefreshCommand.ExecuteAsync(null);

        Assert.Empty(root.Results);
        Assert.Contains("cannot be reached", root.ListMessage);
        Assert.DoesNotContain("DEMO", root.ListMessage + root.Notice);
    }

    [Fact]
    public void Demo_mode_is_explicitly_labelled_demo_content()
    {
        var module = RmaAssessmentModule.Create(demo: true, null, http: null);

        Assert.Equal(CapabilityState.Demo, module.Capability.State);
        var root = Assert.IsType<RmaWorkbenchViewModel>(module.Content);
        Assert.True(root.IsDemo);
        Assert.Contains("DEMO", root.Notice);
        Assert.Contains("DEMO", module.Capability.Reason);
        Assert.IsType<DemoRmaAssessmentApi>(ApiOf(root));
    }

    [Fact]
    public void Demo_mode_ignores_a_supplied_http_client()
    {
        using var http = StubHandler.Client(new StubHandler(_ => throw new HttpRequestException("must not be called")));

        var module = RmaAssessmentModule.Create(demo: true, null, http);

        Assert.IsType<DemoRmaAssessmentApi>(ApiOf((RmaWorkbenchViewModel)module.Content));
    }

    private static object ApiOf(object viewModel) =>
        viewModel.GetType().GetField("_api", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(viewModel)!;
}
