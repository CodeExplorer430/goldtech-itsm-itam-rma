using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Tests;

// A component change that got no answer keeps its warning and stays the same request across a refresh. Demo adapter.
public partial class AssetComponentChangeTests
{
    private const string Unknown = "may or may not be recorded";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refresh_keeps_the_unanswered_warning_and_the_retry_is_the_same_request(bool formReload)
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await form.SubmitCommand.ExecuteAsync(null);

        await (formReload ? form.ReloadLatestCommand.ExecuteAsync(null) : root.RefreshAssetCommand.ExecuteAsync(null));

        Assert.Contains(Unknown, form.ErrorMessage);
        Assert.True(form.HasConflict);
        await form.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal(recorder.ETags[0], recorder.ETags[1]);
        Assert.Equal(1, _demo.WriteCount);
        Assert.Null(form.ErrorMessage);
    }

    [Fact]
    public async Task A_retry_after_another_editor_is_refused_as_never_recorded_and_then_starts_afresh()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await form.SubmitCommand.ExecuteAsync(null);
        _demo.BumpVersion(DemoAssetRepairApi.LaptopId);
        await root.RefreshAssetCommand.ExecuteAsync(null);
        Assert.Contains(Unknown, form.ErrorMessage);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal("\"1\"", recorder.ETags[1]);
        Assert.Contains("changed by someone else", form.ErrorMessage);

        await form.ReloadLatestCommand.ExecuteAsync(null);
        Assert.Null(form.ErrorMessage);
        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Equal("\"2\"", recorder.ETags[2]);
        Assert.NotEqual(recorder.Keys[0], recorder.Keys[2]);
        Assert.Equal(1, _demo.WriteCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refresh_that_shows_the_change_landed_clears_the_warning_and_the_input(bool replacement)
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        if (!replacement)
        {
            form.ClearRemovalCommand.Execute(null);
            form.Slot = "SPARE-1";
        }

        recorder.LoseNextAnswer = true;
        await form.SubmitCommand.ExecuteAsync(null);
        Assert.Contains(Unknown, form.ErrorMessage);

        await root.RefreshAssetCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.False(form.HasConflict);
        Assert.False(form.IsDirty);
        Assert.Contains("was recorded", form.StatusMessage);
        Assert.Equal(1, _demo.WriteCount);
    }

    [Fact]
    public async Task Changing_the_input_drops_the_warning_and_changing_it_back_restores_the_same_request()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await form.SubmitCommand.ExecuteAsync(null);
        _demo.BumpVersion(DemoAssetRepairApi.LaptopId);
        await root.RefreshAssetCommand.ExecuteAsync(null);

        form.Notes = "x";

        Assert.Null(form.ErrorMessage);
        Assert.False(form.HasConflict);

        form.Notes = string.Empty;

        Assert.Contains(Unknown, form.ErrorMessage);
        Assert.True(form.HasConflict);
    }

    [Fact]
    public async Task A_changed_input_is_a_new_request_against_the_latest_version()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await form.SubmitCommand.ExecuteAsync(null);
        _demo.BumpVersion(DemoAssetRepairApi.LaptopId);
        await root.RefreshAssetCommand.ExecuteAsync(null);
        form.Notes = "Different content.";

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.NotEqual(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal("\"2\"", recorder.ETags[1]);
    }

    [Fact]
    public async Task A_retry_refused_for_want_of_a_session_leaves_the_warning_after_the_new_sign_in()
    {
        var (_, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await form.SubmitCommand.ExecuteAsync(null);
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);
        await form.SubmitCommand.ExecuteAsync(null);

        _session.SignIn(new Models.LoginResult("again", DateTimeOffset.UtcNow.AddHours(1)), new Models.CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));

        Assert.Contains(Unknown, form.ErrorMessage);
        Assert.True(form.HasConflict);
    }

    [Fact]
    public async Task The_warning_of_a_second_unanswered_retry_also_follows_the_input()
    {
        var (_, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Network, "ref-1");
        await form.SubmitCommand.ExecuteAsync(null);
        _demo.NextError = new ApiError(ApiErrorKind.Network, "ref-2");
        await form.SubmitCommand.ExecuteAsync(null);

        form.Notes = "x";

        Assert.Null(form.ErrorMessage);
        Assert.False(form.HasConflict);
    }

    [Fact]
    public async Task Discard_ends_the_unanswered_warning()
    {
        var (root, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await form.SubmitCommand.ExecuteAsync(null);

        form.DiscardCommand.Execute(null);
        await root.RefreshAssetCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.False(form.HasConflict);
    }

    [Fact]
    public async Task Discard_keeps_the_key_so_entering_the_same_change_again_is_a_replay()
    {
        var recorder = new RecordingAssetApi(_demo) { LoseNextAnswer = true };
        var (_, form) = await OpenReplacementAsync(recorder);
        var slot = form.SelectedRemoval!;
        await form.SubmitCommand.ExecuteAsync(null);

        form.DiscardCommand.Execute(null);
        form.SelectedRemoval = slot;
        form.RemovedCondition = "Fails SMART self-test";
        form.InstalledCategory = "SSD";
        form.InstalledSerial = DemoAssetRepairApi.SpareSsdSerial;
        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal(recorder.ETags[0], recorder.ETags[1]);
        Assert.Equal(1, _demo.WriteCount);
    }
}
