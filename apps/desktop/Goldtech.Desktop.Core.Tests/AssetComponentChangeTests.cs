using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Tests;

// SPEC-003 component-change command against the DEMO adapter (imitates the PUBLISHED contract with synthetic data). Not backend evidence.
[Trait("Kind", "Mock")]
public partial class AssetComponentChangeTests
{
    private readonly DemoAssetRepairApi _demo = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    /// <summary>Opens the laptop and fills a valid replacement of its SSD.</summary>
    private async Task<(AssetRepairViewModel Root, ComponentChangeViewModel Form)> OpenReplacementAsync(IAssetRepairApi? api = null)
    {
        var root = new AssetRepairViewModel(api ?? _demo, _session);
        await root.LoadAssetsCommand.ExecuteAsync(null);
        await root.OpenAssetCommand.ExecuteAsync(root.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));
        var form = root.Change!;
        form.SelectedRemoval = form.InstalledComponents.Single(c => c.Category == "SSD");
        form.RemovedCondition = "Fails SMART self-test";
        form.InstalledCategory = "SSD";
        form.InstalledSerial = DemoAssetRepairApi.SpareSsdSerial;
        return (root, form);
    }

    [Fact]
    public async Task Valid_replacement_sends_one_request_and_server_attributed_records_appear()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        Assert.Equal("M.2-1", form.Slot);
        var before = root.ComponentChanges.Count;
        var removedInstallation = form.SelectedRemoval!.InstallationId;

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.Equal(1, _demo.ComponentChangeCalls);
        var sent = Assert.Single(recorder.Changes);
        Assert.Equal(removedInstallation, sent.RemovedInstallationId);
        Assert.Equal(new NewComponentPart("SSD", DemoAssetRepairApi.SpareSsdSerial), sent.NewComponent);
        Assert.Equal("M.2-1", sent.Slot);
        Assert.Equal(before + 1, root.ComponentChanges.Count);
        var record = root.ComponentChanges[0];
        Assert.Equal(DemoTicketApi.TechnicianId, record.ActorId);
        Assert.Equal(ComponentChangeKind.Replacement, record.Kind);
        Assert.Equal(removedInstallation, record.RemovedInstallationId);
        Assert.Contains($"serial {DemoAssetRepairApi.LaptopSsdSerial}", record.Notes);
        Assert.Contains(root.Components, c => c.SerialNumber == DemoAssetRepairApi.SpareSsdSerial);
        Assert.DoesNotContain(root.Components, c => c.SerialNumber == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.Equal("\"2\"", root.Asset!.ETag);
        Assert.Equal("\"2\"", form.Asset.ETag);
        Assert.Equal(string.Empty, form.InstalledSerial);
        Assert.Null(form.SelectedRemoval);
        Assert.NotNull(form.StatusMessage);
    }

    [Fact]
    public async Task The_note_that_is_sent_is_exactly_the_previewed_note()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (_, form) = await OpenReplacementAsync(recorder);
        form.Notes = "Swapped at the bench.";
        form.AddVerificationCommand.Execute(null);
        form.Verification[0].Check = "Drive detected";
        form.Verification[0].Result = VerificationResult.Passed;
        form.Verification[0].Evidence = "Listed in firmware";
        var preview = form.NotesPreview;

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(preview, Assert.Single(recorder.Changes).Notes);
        Assert.Contains("- Drive detected: Passed; evidence: Listed in firmware", preview);
        Assert.Contains("Removed part condition or reason: Fails SMART self-test", preview);
    }

    [Fact]
    public async Task Install_only_into_an_empty_slot_sends_no_removal()
    {
        var recorder = new RecordingAssetApi(_demo);
        var root = new AssetRepairViewModel(recorder, _session);
        await root.LoadAssetsCommand.ExecuteAsync(null);
        await root.OpenAssetCommand.ExecuteAsync(root.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));
        var form = root.Change!;
        form.InstalledCategory = "Network card";
        form.Slot = "pcie-1";

        await form.SubmitCommand.ExecuteAsync(null);

        var sent = Assert.Single(recorder.Changes);
        Assert.Null(sent.RemovedInstallationId);
        Assert.Equal(new NewComponentPart("Network card", null), sent.NewComponent);
        Assert.Equal("pcie-1", sent.Slot);
        Assert.Contains(root.Components, c => c.Slot == "PCIE-1"); // the server normalizes slots to upper case
        Assert.Equal(ComponentChangeKind.Installation, root.ComponentChanges[0].Kind);
    }

    [Fact]
    public async Task Removal_only_sends_no_new_component_and_no_slot()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        form.InstalledCategory = string.Empty;
        form.InstalledSerial = string.Empty;
        form.Slot = string.Empty;

        await form.SubmitCommand.ExecuteAsync(null);

        var sent = Assert.Single(recorder.Changes);
        Assert.NotNull(sent.RemovedInstallationId);
        Assert.Null(sent.NewComponent);
        Assert.Null(sent.Slot);
        Assert.DoesNotContain(root.Components, c => c.SerialNumber == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.Equal(ComponentChangeKind.Removal, root.ComponentChanges[0].Kind);
    }

    [Fact]
    public async Task Duplicate_submit_while_in_flight_sends_nothing_more()
    {
        var (_, form) = await OpenReplacementAsync();
        var release = new TaskCompletionSource();
        _demo.Gate = release.Task;

        var first = form.SubmitCommand.ExecuteAsync(null);
        var second = form.SubmitCommand.ExecuteAsync(null);
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, _demo.ComponentChangeCalls);
        Assert.Equal(1, _demo.WriteCount);
        Assert.Null(form.ErrorMessage);
    }

    [Fact]
    public async Task Stale_version_keeps_input_offers_reload_and_retry_uses_the_new_etag_and_a_new_key()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        var changesBefore = root.ComponentChanges.Count;
        _demo.BumpVersion(DemoAssetRepairApi.LaptopId);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(form.HasConflict);
        Assert.Contains("Reload", form.ErrorMessage);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
        Assert.Equal("Fails SMART self-test", form.RemovedCondition);
        Assert.Equal(changesBefore, root.ComponentChanges.Count);
        Assert.Equal(0, _demo.WriteCount);

        await form.ReloadLatestCommand.ExecuteAsync(null);
        Assert.False(form.HasConflict);
        Assert.Equal("\"2\"", form.Asset.ETag);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
        Assert.NotNull(form.SelectedRemoval); // the removal choice survives the list refresh

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.Equal(["\"1\"", "\"2\""], recorder.ETags);
        Assert.NotEqual(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal(changesBefore + 1, root.ComponentChanges.Count);
        Assert.Equal(1, _demo.WriteCount);
    }

    [Fact]
    public async Task Retry_after_network_failure_reuses_the_idempotency_key_and_records_once()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(recorder);
        _demo.NextError = new ApiError(ApiErrorKind.Network);

        await form.SubmitCommand.ExecuteAsync(null);
        Assert.Contains("may or may not be recorded", form.ErrorMessage);
        Assert.True(form.HasConflict); // offers "Reload latest" so the history can be checked
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(2, recorder.Keys.Count);
        Assert.Equal(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal(recorder.ETags[0], recorder.ETags[1]);
        Assert.Equal(1, _demo.WriteCount);
        Assert.Single(root.ComponentChanges);
    }

    [Fact]
    public async Task Server_replay_of_an_identical_request_does_not_record_a_second_change()
    {
        var (_, form) = await OpenReplacementAsync();
        var change = new ComponentChange(form.SelectedRemoval!.InstallationId, new NewComponentPart("SSD", "REPLAY-1"), "M.2-1", "note");

        var first = await _demo.RecordComponentChangeAsync(DemoAssetRepairApi.LaptopId, change, "\"1\"", "key-1", TestContext.Current.CancellationToken);
        var second = await _demo.RecordComponentChangeAsync(DemoAssetRepairApi.LaptopId, change, "\"1\"", "key-1", TestContext.Current.CancellationToken);
        var different = await _demo.RecordComponentChangeAsync(DemoAssetRepairApi.LaptopId, change with { Notes = "other" }, "\"1\"", "key-1", TestContext.Current.CancellationToken);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(first.Value!.ETag, second.Value!.ETag);
        Assert.Equal(1, _demo.WriteCount);
        Assert.Equal("idempotency_mismatch", different.Error!.Code);
    }

    [Fact]
    public async Task Occupied_slot_is_rejected_with_the_reason_and_nothing_is_recorded()
    {
        var (root, form) = await OpenReplacementAsync();
        form.SelectedRemoval = null; // keep the SSD installed, so its slot is occupied
        form.RemovedCondition = string.Empty;
        form.Slot = "M.2-1";
        var changesBefore = root.ComponentChanges.Count;

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Contains("already holds an installed part", form.ErrorMessage);
        Assert.True(form.HasConflict); // a fresh read helps the user see the occupant
        Assert.False(form.IsReadOnly);
        Assert.Equal(0, _demo.WriteCount);
        Assert.Equal(changesBefore, root.ComponentChanges.Count);
        Assert.Contains(root.Components, c => c.SerialNumber == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Component_already_installed_is_rejected_without_a_conflict_state()
    {
        var (_, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Rejected, Code: "component_already_installed");

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Contains("already installed", form.ErrorMessage);
        Assert.False(form.HasConflict);
        Assert.Equal(0, _demo.WriteCount);
    }

    [Fact]
    public async Task Removed_installation_that_is_gone_asks_for_a_reload_and_keeps_the_input()
    {
        var (_, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.NotFound, Code: "installation_not_found");

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(form.HasConflict);
        Assert.Contains("no longer installed", form.ErrorMessage);
        Assert.False(form.IsReadOnly);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Forbidden_makes_the_form_read_only_and_keeps_input()
    {
        var (root, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden, Code: "technician_required");

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(form.IsReadOnly);
        Assert.False(form.CanEdit);
        Assert.False(form.SubmitCommand.CanExecute(null));
        Assert.Contains("Read-only", form.BlockedReason);
        Assert.Contains("Only the technician assigned", form.ErrorMessage);
        Assert.True(root.IsReadOnly);
        form.AddVerificationCommand.Execute(null);
        Assert.Empty(form.Verification);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Not_found_on_write_means_the_asset_is_gone_and_the_form_turns_read_only()
    {
        var (_, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.NotFound, Code: "technician_required");

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(form.IsReadOnly);
        Assert.Contains("not available to you", form.BlockedReason);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Unauthorized_on_submit_marks_the_session_expired_and_keeps_input()
    {
        var (_, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Precondition_required_is_reported_as_a_client_defect_and_nothing_is_recorded()
    {
        var (_, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Server, Code: "precondition_required");

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Contains("no version precondition", form.ErrorMessage);
        Assert.Equal(0, _demo.WriteCount);
    }

    [Fact]
    public async Task Late_write_refresh_never_overwrites_an_asset_opened_meanwhile()
    {
        var (root, form) = await OpenReplacementAsync();
        var release = new TaskCompletionSource();
        _demo.ReadGate = release.Task; // the write is answered at once; the refresh that follows it is held by the server
        var write = form.SubmitCommand.ExecuteAsync(null);
        Assert.False(form.IsDirty); // committed: nothing is left to protect, so the user may move on

        _demo.ReadGate = null;
        await root.OpenAssetCommand.ExecuteAsync(root.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.DesktopId));
        release.SetResult();
        await write;

        Assert.Equal(DemoAssetRepairApi.DesktopId, root.Asset!.Id);
        Assert.DoesNotContain(root.Components, c => c.SerialNumber == DemoAssetRepairApi.SpareSsdSerial);
        Assert.Empty(root.ComponentChanges);
    }
}

/// <summary>Records what the component-change command sends while delegating to the demo adapter.</summary>
internal sealed class RecordingAssetApi(DemoAssetRepairApi inner) : IAssetRepairApi
{
    public List<string> Keys { get; } = [];

    public List<string> ETags { get; } = [];

    public List<ComponentChange> Changes { get; } = [];

    /// <summary>Every read that reached the port (list, asset, QR, records): zero new reads proves a command stopped before any request.</summary>
    public int Reads { get; private set; }

    public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? after, int limit, CancellationToken ct)
    {
        Reads++;
        return inner.ListAssetsAsync(after, limit, ct);
    }

    public Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct)
    {
        Reads++;
        return inner.GetAssetAsync(id, ct);
    }

    public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct)
    {
        Reads++;
        return inner.FindByQrTokenAsync(token, ct);
    }

    public Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct)
    {
        Reads++;
        return inner.GetRecordsAsync(id, ct);
    }

    /// <summary>When set, the next change is applied by the demo server but its answer never arrives.</summary>
    public bool LoseNextAnswer { get; set; }

    public async Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct)
    {
        Keys.Add(idempotencyKey);
        ETags.Add(etag);
        Changes.Add(change);
        var result = await inner.RecordComponentChangeAsync(id, change, etag, idempotencyKey, ct);
        if (!LoseNextAnswer)
        {
            return result;
        }

        LoseNextAnswer = false;
        return ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.Network));
    }
}
