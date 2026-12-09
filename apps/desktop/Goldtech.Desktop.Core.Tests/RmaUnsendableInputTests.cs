using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// Typed input the server can no longer take must never lock the case list, and a landed repair action is never added again.
[Trait("Kind", "Mock")]
public class RmaUnsendableInputTests
{
    private const string Second = "Replaced the left micro switch";

    private readonly DemoRmaAssessmentApi _demo = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<RmaWorkbenchViewModel> OpenInListAsync()
    {
        var workbench = new RmaWorkbenchViewModel(_demo, isDemo: true, TestSupport.SignedInTechnician());
        await workbench.RefreshCommand.ExecuteAsync(null);
        workbench.SelectedResult = workbench.Results.Single(r => r.CaseId == DemoRmaAssessmentApi.AssessingCaseId);
        FillDraft(workbench.Assessment);
        await workbench.Assessment.SaveDraftCommand.ExecuteAsync(null);
        return workbench;
    }

    [Theory]
    [InlineData("description")]
    [InlineData("parts")]
    [InlineData("minutes")]
    public async Task Completion_is_blocked_while_a_repair_action_is_typed_but_not_added(string box)
    {
        var vm = (await OpenInListAsync()).Assessment;
        Assert.True(vm.CompleteEvaluationCommand.CanExecute(null));

        switch (box)
        {
            case "description": vm.RepairDescription = "typed"; break;
            case "parts": vm.RepairParts = "typed"; break;
            default: vm.RepairMinutesText = "5"; break;
        }

        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));
        Assert.Contains("repair action", vm.CompleteBlockedReason);

        vm.RepairDescription = vm.RepairParts = vm.RepairMinutesText = string.Empty;
        Assert.True(vm.CompleteEvaluationCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("completed-elsewhere")]
    [InlineData("reassigned")] // the server then answers 404, not 403
    public async Task A_case_that_turned_read_only_offers_a_discard_that_releases_the_list(string how)
    {
        var workbench = await OpenInListAsync();
        var vm = workbench.Assessment;
        var open = workbench.SelectedResult!;
        var other = workbench.Results.First(r => r.CaseId != open.CaseId);
        vm.RepairDescription = "typed but never added";
        Assert.False(vm.CanDiscardInput); // while the case can take it, the input is not thrown away from here
        if (how == "refused")
        {
            vm.DiagnosisText = "Edited diagnosis";
            _demo.NextError = new ApiError(ApiErrorKind.Forbidden, Code: "assigned_technician_required");
            await vm.SaveDraftCommand.ExecuteAsync(null);
        }
        else if (how == "reassigned")
        {
            _demo.NextError = new ApiError(ApiErrorKind.NotFound, Code: "not_found");
            await vm.ReloadLatestCommand.ExecuteAsync(null);
        }
        else
        {
            Assert.True((await _demo.CompleteAssessmentAsync(open.CaseId, vm.Current!.ETag, "web", Ct)).IsSuccess);
            await vm.ReloadLatestCommand.ExecuteAsync(null);
        }

        Assert.False(vm.CanEdit);
        workbench.SelectedResult = other; // still refused: nothing is lost silently
        Assert.Equal(open.CaseId, vm.Current!.CaseId);
        Assert.Equal("typed but never added", vm.RepairDescription);
        Assert.True(vm.CanDiscardInput);

        vm.DiscardInputCommand.Execute(null);

        Assert.False(vm.HasUnsavedInput);
        Assert.False(vm.CanDiscardInput);
        Assert.Equal(vm.Current!.SavedText, vm.BuildDraft());
        workbench.SelectedResult = other;
        Assert.Equal(other.CaseId, vm.Current!.CaseId);
    }

    // The view cannot run here: this pins the button that reaches the command.
    [Fact]
    public void The_rma_view_has_the_discard_button()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(root.FullName, "Goldtech.Desktop", "Views")))
        {
            root = root.Parent!;
        }

        var xaml = File.ReadAllText(Path.Combine(root.FullName, "Goldtech.Desktop", "Views", "Rma", "RmaAssessmentView.xaml"));

        Assert.Contains("Command=\"{Binding DiscardInputCommand}\"", xaml);
        Assert.Contains("Binding CanDiscardInput", xaml);
    }

    /// <summary>The save landed, its answer did not; then the technician adds another action and reloads.</summary>
    private async Task<RmaAssessmentViewModel> LandedSaveThenAnotherActionAsync(string secondDescription, string? existingEvidence = null)
    {
        if (existingEvidence is not null)
        {
            var seed = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessingCaseId);
            FillDraft(seed);
            Assert.True((await _demo.SaveAssessmentAsync(seed.Current!.CaseId, seed.BuildDraft() with { Evidence = existingEvidence }, seed.Current.ETag, "web", Ct)).IsSuccess);
        }

        var api = new RmaWriteAccessTests.ManualWritesApi(_demo);
        var vm = await OpenAsync(api, DemoRmaAssessmentApi.AssessingCaseId);
        if (existingEvidence is null)
        {
            FillDraft(vm);
        }
        else
        {
            vm.RepairDescription = "Reseated the cable";
            vm.AddRepairActionCommand.Execute(null);
        }

        var inFlight = vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.True((await _demo.SaveAssessmentAsync(vm.Current!.CaseId, vm.BuildDraft(), vm.Current.ETag, "lost", Ct)).IsSuccess);
        api.Pending[0].SetResult(ApiResult<RmaCase>.Fail(new ApiError(ApiErrorKind.Timeout)));
        await inFlight;

        vm.RepairDescription = secondDescription;
        vm.AddRepairActionCommand.Execute(null);
        await vm.ReloadLatestCommand.ExecuteAsync(null);
        return vm;
    }

    private static int Occurrences(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;

    [Theory]
    [InlineData(null)]
    [InlineData("Free text written in Web")]
    public async Task After_a_landed_save_only_the_new_action_is_still_to_be_added(string? existingEvidence)
    {
        var vm = await LandedSaveThenAnotherActionAsync(Second, existingEvidence);

        Assert.Equal([Second], vm.PendingActions);
        var evidence = vm.BuildDraft().Evidence;
        Assert.Equal(1, Occurrences(evidence, Second));
        foreach (var saved in evidence.Split('\n'))
        {
            Assert.Equal(1, Occurrences(evidence, saved));
        }
    }

    [Fact]
    public async Task An_action_performed_twice_is_still_added_the_second_time()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessingCaseId);
        FillDraft(vm);
        var first = vm.PendingActions.Single();

        var again = await LandedSaveThenAnotherActionAsync(first);

        Assert.Equal([first], again.PendingActions);
        Assert.Equal(2, Occurrences(again.BuildDraft().Evidence, first));
    }
}
