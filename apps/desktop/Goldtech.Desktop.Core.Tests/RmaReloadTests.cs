using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.Rma;
using static Goldtech.Desktop.Core.Tests.RmaTestSupport;

namespace Goldtech.Desktop.Core.Tests;

// "Reload latest (keeps your input)" must never replace the server's newer findings or disposition silently, finding rows need
// distinct accessible names, and the case list must load again after a user switch. Synthetic demo fixtures.
[Trait("Kind", "Mock")]
public class RmaReloadTests
{
    private readonly DemoRmaAssessmentApi _demo = new();

    /// <summary>"Mine" has a saved assessment open; "theirs" is the same case opened elsewhere (another window or a Web edit).</summary>
    private async Task<(RmaAssessmentViewModel Mine, RmaAssessmentViewModel Theirs)> TwoEditorsAsync()
    {
        var mine = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(mine);
        await mine.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(mine.ErrorMessage);
        var theirs = await OpenAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        return (mine, theirs);
    }

    private static async Task SaveAsync(RmaAssessmentViewModel vm)
    {
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task A_version_bump_without_text_changes_needs_no_notice()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        FillDraft(vm, "Keep me.");
        _demo.BumpVersion(DemoRmaAssessmentApi.AssignedCaseId);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.True(vm.HasConflict);

        await vm.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Null(vm.ServerChangeNotice);
        Assert.Equal("Keep me.", vm.RecommendationNotes);
    }

    [Fact]
    public async Task Typed_text_over_a_newer_server_text_is_kept_but_the_overwrite_is_announced_until_it_is_saved()
    {
        var (mine, theirs) = await TwoEditorsAsync();
        theirs.DiagnosisText = "Server-side diagnosis.";
        theirs.SelectedDisposition = RecommendedDisposition.Swap;
        theirs.RecommendationNotes = "Server-side note.";
        await SaveAsync(theirs);
        mine.DiagnosisText = "My diagnosis.";
        mine.SelectedDisposition = RecommendedDisposition.FurtherEvaluation;
        mine.RecommendationNotes = "My note.";
        await mine.SaveDraftCommand.ExecuteAsync(null);
        Assert.True(mine.HasConflict);

        await mine.ReloadLatestCommand.ExecuteAsync(null);

        Assert.False(mine.HasConflict);
        Assert.Equal("My diagnosis.", mine.DiagnosisText); // the input is not discarded
        Assert.Equal(RecommendedDisposition.FurtherEvaluation, mine.SelectedDisposition);
        Assert.Equal("Recommend unit swap - Server-side note.", mine.Current!.Disposition);
        Assert.Equal(
            "The server copy of findings and disposition changed while you were editing; your text will replace it when you save.",
            mine.ServerChangeNotice);

        await SaveAsync(mine); // saving is the explicit, knowing step

        Assert.Null(mine.ServerChangeNotice);
        Assert.Equal("Further evaluation recommended - My note.", mine.Current!.Disposition);
    }

    [Fact]
    public async Task Only_the_field_the_user_typed_over_is_named()
    {
        var (mine, theirs) = await TwoEditorsAsync();
        theirs.RecommendationNotes = "Server-side note.";
        await SaveAsync(theirs);
        mine.RecommendationNotes = "My note.";
        await mine.SaveDraftCommand.ExecuteAsync(null);

        await mine.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Equal("The server copy of disposition changed while you were editing; your text will replace it when you save.", mine.ServerChangeNotice);
    }

    [Fact]
    public async Task A_field_the_user_did_not_touch_adopts_the_server_text_and_says_so()
    {
        var (mine, theirs) = await TwoEditorsAsync();
        theirs.SelectedDisposition = RecommendedDisposition.Swap;
        theirs.RecommendationNotes = "Server-side note.";
        await SaveAsync(theirs);
        mine.DiagnosisText = "My diagnosis."; // findings edited, disposition untouched
        await mine.SaveDraftCommand.ExecuteAsync(null);
        Assert.True(mine.HasConflict);

        await mine.ReloadLatestCommand.ExecuteAsync(null);

        Assert.Equal("My diagnosis.", mine.DiagnosisText);
        Assert.Equal(RecommendedDisposition.Swap, mine.SelectedDisposition);
        Assert.Equal("Server-side note.", mine.RecommendationNotes);
        Assert.Equal("The latest server text for disposition was loaded because you had not changed it.", mine.ServerChangeNotice);
        Assert.DoesNotContain("will replace", mine.ServerChangeNotice);

        await SaveAsync(mine);

        Assert.Equal(theirs.Current!.Disposition, mine.Current!.Disposition); // the newer server disposition survived
        Assert.Null(mine.ServerChangeNotice);
    }

    [Fact]
    public async Task The_overwrite_notice_goes_away_when_the_typed_text_matches_the_server_again()
    {
        var (mine, theirs) = await TwoEditorsAsync();
        theirs.RecommendationNotes = "Server-side note.";
        await SaveAsync(theirs);
        mine.RecommendationNotes = "My note.";
        await mine.SaveDraftCommand.ExecuteAsync(null);
        await mine.ReloadLatestCommand.ExecuteAsync(null);
        Assert.NotNull(mine.ServerChangeNotice);

        mine.RecommendationNotes = "Server-side note.";

        Assert.Null(mine.ServerChangeNotice);
    }

    [Fact]
    public async Task Opening_a_case_again_clears_the_notice()
    {
        var (mine, theirs) = await TwoEditorsAsync();
        theirs.RecommendationNotes = "Server-side note.";
        await SaveAsync(theirs);
        mine.RecommendationNotes = "My note.";
        await mine.SaveDraftCommand.ExecuteAsync(null);
        await mine.ReloadLatestCommand.ExecuteAsync(null);
        Assert.NotNull(mine.ServerChangeNotice);

        await mine.LoadCommand.ExecuteAsync(DemoRmaAssessmentApi.AssignedCaseId);

        Assert.Null(mine.ServerChangeNotice);
        Assert.Equal("Server-side note.", mine.RecommendationNotes);
    }

    [Fact]
    public async Task Finding_rows_get_distinct_accessible_names_that_follow_their_position()
    {
        var vm = await OpenAssessingAsync(_demo, DemoRmaAssessmentApi.AssignedCaseId);
        for (var i = 0; i < 3; i++)
        {
            vm.AddFindingRowCommand.Execute(null);
        }

        Assert.Equal([1, 2, 3], vm.FindingRows.Select(r => r.Number));
        Assert.Equal("Inspected area, row 2", vm.FindingRows[1].AreaName);
        Assert.Equal("Inspection result, row 2", vm.FindingRows[1].ResultName);
        Assert.Equal("Observation, row 2", vm.FindingRows[1].ObservationName);
        Assert.Equal("Remove finding row 2", vm.FindingRows[1].RemoveName);
        Assert.All(new Func<FindingRowViewModel, string>[] { r => r.AreaName, r => r.ResultName, r => r.ObservationName, r => r.RemoveName }, name =>
            Assert.Equal(3, vm.FindingRows.Select(name).Distinct().Count()));
        Assert.All(vm.FindingRows, r => Assert.Contains("Remove", r.RemoveName)); // WCAG 2.5.3: the visible button text is in the name

        vm.RemoveFindingRowCommand.Execute(vm.FindingRows[0]);

        Assert.Equal([1, 2], vm.FindingRows.Select(r => r.Number));
        Assert.Equal(["Remove finding row 1", "Remove finding row 2"], vm.FindingRows.Select(r => r.RemoveName));
    }

    [Fact]
    public async Task Rows_loaded_from_the_server_are_numbered_too()
    {
        var vm = await OpenAsync(_demo, DemoRmaAssessmentApi.AssessedCaseId);

        Assert.Equal("Inspected area, row 1", Assert.Single(vm.FindingRows).AreaName);
    }

    [Fact]
    public async Task The_case_list_asks_to_load_again_when_a_different_user_signs_in_after_an_expiry()
    {
        var session = TestSupport.SignedInTechnician();
        var vm = new RmaWorkbenchViewModel(_demo, isDemo: true, session);
        var signals = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RmaWorkbenchViewModel.NeedsInitialLoad))
            {
                signals.Add(vm.NeedsInitialLoad);
            }
        };
        Assert.True(vm.NeedsInitialLoad);
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.False(vm.NeedsInitialLoad);
        Assert.NotEmpty(vm.Results);

        session.ReportExpired(); // the sign-in screen covers the module, which stays loaded
        Assert.False(vm.NeedsInitialLoad);
        session.SignIn(new LoginResult("other-token", DateTimeOffset.UtcNow.AddHours(8)), new CurrentUser(Guid.NewGuid(), ["Technician"]));
        signals.Clear();
        ((IModuleReset)vm).Reset(); // what the shell does for a different user

        Assert.Empty(vm.Results);
        Assert.True(vm.NeedsInitialLoad);
        Assert.Contains(true, signals); // the view reloads when it sees this change
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.Results);
        Assert.False(vm.NeedsInitialLoad);
    }

    [Fact]
    public async Task No_load_is_requested_while_nobody_is_signed_in()
    {
        var session = TestSupport.SignedInTechnician();
        var vm = new RmaWorkbenchViewModel(_demo, isDemo: true, session);
        await vm.RefreshCommand.ExecuteAsync(null);
        var signals = new List<bool>();
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(RmaWorkbenchViewModel.NeedsInitialLoad))
            {
                signals.Add(vm.NeedsInitialLoad);
            }
        };

        session.SignOut();
        ((IModuleReset)vm).Reset(); // the shell signs out first, then resets the modules

        Assert.False(vm.NeedsInitialLoad);
        Assert.DoesNotContain(true, signals);

        session.SignIn(new LoginResult("next-token", DateTimeOffset.UtcNow.AddHours(8)), new CurrentUser(Guid.NewGuid(), ["Technician"]));

        Assert.True(vm.NeedsInitialLoad); // signing in makes the load due
        Assert.Contains(true, signals);
    }
}
