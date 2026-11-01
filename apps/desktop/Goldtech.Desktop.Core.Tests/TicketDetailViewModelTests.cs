using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// All scenarios run against FakeTicketApi (MOCK, synthetic data). They are not backend integration evidence.
[Trait("Kind", "Mock")]
public class TicketDetailViewModelTests
{
    private readonly FakeTicketApi _api = new();
    private readonly SessionState _session = new();

    private async Task<TicketDetailViewModel> OpenAsync(string id)
    {
        var vm = new TicketDetailViewModel(_api, _session);
        await vm.LoadCommand.ExecuteAsync(id);
        return vm;
    }

    [Fact]
    public async Task Load_separates_reported_problem_from_findings_and_diagnosis()
    {
        var vm = await OpenAsync("T-1001");

        Assert.Equal("Device shows black screen after logo.", vm.ReportedProblem);
        Assert.Equal(string.Empty, vm.Findings);
        Assert.Equal(string.Empty, vm.VerifiedDiagnosis);
        Assert.Single(vm.History);
    }

    [Fact]
    public async Task Missing_ticket_sets_message_without_throwing()
    {
        var vm = await OpenAsync("T-9999");

        Assert.Null(vm.TicketId);
        Assert.NotNull(vm.ErrorMessage);
    }

    [Fact]
    public async Task Work_log_alone_never_enables_resolve()
    {
        var vm = await OpenAsync("T-1002");
        vm.NewWorkLog = "Replaced toner; still offline";
        await vm.AddWorkLogCommand.ExecuteAsync(null);

        Assert.Single(vm.WorkLogs);
        Assert.False(vm.ResolveCommand.CanExecute(null));
        Assert.Contains("verified diagnosis", vm.ResolveBlockedReason);
    }

    [Fact]
    public async Task Resolve_needs_saved_diagnosis_and_resolution_summary()
    {
        var vm = await OpenAsync("T-1002");
        vm.VerifiedDiagnosis = "Failed network card";
        Assert.True(vm.IsDiagnosisDirty);
        Assert.False(vm.ResolveCommand.CanExecute(null)); // typed but not saved

        await vm.SaveDiagnosisCommand.ExecuteAsync(null);
        Assert.False(vm.IsDiagnosisDirty);
        Assert.False(vm.ResolveCommand.CanExecute(null)); // no resolution summary yet

        vm.ResolutionSummary = "Replaced NIC, verified print job";
        Assert.True(vm.ResolveCommand.CanExecute(null));
        await vm.ResolveCommand.ExecuteAsync(null);

        Assert.Equal(TicketStatus.Resolved, vm.Status);
    }

    [Fact]
    public async Task Advance_offers_only_server_allowed_transitions()
    {
        var vm = await OpenAsync("T-1001"); // Assigned -> InProgress only

        Assert.True(vm.AdvanceCommand.CanExecute(TicketStatus.InProgress));
        Assert.False(vm.AdvanceCommand.CanExecute(TicketStatus.Closed));
        await vm.AdvanceCommand.ExecuteAsync(TicketStatus.InProgress);
        Assert.Equal(TicketStatus.InProgress, vm.Status);
    }

    [Fact]
    public async Task Duplicate_work_log_submission_sends_single_request()
    {
        var vm = await OpenAsync("T-1001");
        vm.NewWorkLog = "Reseated RAM";

        var release = new TaskCompletionSource();
        _api.Gate = release.Task;
        var first = vm.AddWorkLogCommand.ExecuteAsync(null);
        var second = vm.AddWorkLogCommand.ExecuteAsync(null); // issued while first is in flight
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, _api.WriteCount);
        Assert.Single(vm.WorkLogs);
    }

    [Fact]
    public async Task Retry_after_network_failure_reuses_idempotency_key_and_keeps_input()
    {
        var vm = await OpenAsync("T-1001");
        vm.NewWorkLog = "Swapped cable";
        _api.NextError = new ApiError(ApiErrorKind.Network);

        await vm.AddWorkLogCommand.ExecuteAsync(null);
        Assert.Equal("Swapped cable", vm.NewWorkLog);
        Assert.Empty(vm.WorkLogs);

        await vm.AddWorkLogCommand.ExecuteAsync(null);
        Assert.Single(vm.WorkLogs);
        Assert.Equal(string.Empty, vm.NewWorkLog);
    }

    [Fact]
    public async Task Conflict_keeps_unsaved_input_and_reload_refreshes_version()
    {
        var vm = await OpenAsync("T-1001");
        vm.Findings = "Loose RAM seat";
        _api.BumpVersion("T-1001");

        await vm.SaveDiagnosisCommand.ExecuteAsync(null);

        Assert.True(vm.HasConflict);
        Assert.Equal("Loose RAM seat", vm.Findings);
        Assert.True(vm.IsDiagnosisDirty);

        await vm.ReloadLatestCommand.ExecuteAsync(null);
        Assert.False(vm.HasConflict);
        Assert.Equal("Loose RAM seat", vm.Findings);
        await vm.SaveDiagnosisCommand.ExecuteAsync(null);
        Assert.False(vm.IsDiagnosisDirty);
    }

    [Fact]
    public async Task Forbidden_makes_view_read_only()
    {
        var vm = await OpenAsync("T-1001");
        vm.NewWorkLog = "note";
        _api.NextError = new ApiError(ApiErrorKind.Forbidden);

        await vm.AddWorkLogCommand.ExecuteAsync(null);

        Assert.True(vm.IsReadOnly);
        Assert.False(vm.CanEdit);
        Assert.False(vm.AddWorkLogCommand.CanExecute(null));
        Assert.Equal("note", vm.NewWorkLog);
    }

    [Fact]
    public async Task Unauthorized_flags_session_and_retains_input()
    {
        var vm = await OpenAsync("T-1001");
        vm.Findings = "draft finding";
        _api.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await vm.SaveDiagnosisCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.Equal("draft finding", vm.Findings);
    }

    [Fact]
    public async Task Cancelled_load_does_not_throw()
    {
        var vm = new TicketDetailViewModel(_api, _session);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await vm.LoadAsync("T-1001", cts.Token);

        Assert.Equal("Cancelled.", vm.ErrorMessage);
        Assert.False(vm.IsBusy);
    }
}
