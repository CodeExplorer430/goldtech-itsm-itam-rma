using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Tests;

// SPEC-003 component-change command against the DEMO adapter (PROPOSED issue #8 contract). Not backend evidence.
[Trait("Kind", "Mock")]
public class AssetComponentChangeTests
{
    private readonly DemoAssetRepairApi _demo = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private async Task<(AssetRepairViewModel Root, ComponentChangeViewModel Form)> OpenRepairAsync(IAssetRepairApi? api = null)
    {
        var root = new AssetRepairViewModel(api ?? _demo, _session);
        await root.LoadWorkCommand.ExecuteAsync(null);
        await root.OpenWorkItemCommand.ExecuteAsync(root.WorkItems[0]);
        await root.OpenRepairCommand.ExecuteAsync(null);
        var form = root.Change!;
        form.SelectedInstalledComponent = form.InstalledComponents.Single(c => c.Category == "SSD");
        form.RemovedCondition = "Fails SMART self-test";
        form.InstalledCategory = "SSD";
        form.InstalledSerial = DemoAssetRepairApi.SpareSsdSerial;
        return (root, form);
    }

    [Fact]
    public async Task Valid_change_sends_one_request_and_server_attributed_history_appears()
    {
        var (root, form) = await OpenRepairAsync();
        Assert.Equal("M.2 slot 1", form.Slot);
        Assert.Equal(DemoAssetRepairApi.LaptopSsdSerial, form.RemovedSerial);
        var before = root.ComponentHistory.Count;

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.Equal(1, _demo.ComponentChangeCalls);
        Assert.Equal(before + 1, root.ComponentHistory.Count);
        var entry = root.ComponentHistory[0];
        Assert.Equal(DemoTicketApi.TechnicianId, entry.ActorId);
        Assert.Equal(DemoAssetRepairApi.LaptopSsdSerial, entry.RemovedSerial);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, entry.InstalledSerial);
        Assert.Equal(form.Repair.Id, entry.RepairId);
        Assert.Contains(root.Components, c => c.Serial == DemoAssetRepairApi.SpareSsdSerial);
        Assert.Equal(string.Empty, form.InstalledSerial);
        Assert.NotNull(form.StatusMessage);
    }

    [Fact]
    public async Task Duplicate_submit_while_in_flight_sends_nothing_more()
    {
        var (_, form) = await OpenRepairAsync();
        var release = new TaskCompletionSource();
        _demo.Gate = release.Task;

        var first = form.SubmitCommand.ExecuteAsync(null);
        var second = form.SubmitCommand.ExecuteAsync(null);
        release.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(1, _demo.ComponentChangeCalls);
        Assert.Null(form.ErrorMessage);
    }

    [Fact]
    public async Task Stale_version_keeps_input_offers_reload_and_retry_uses_a_new_key()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (root, form) = await OpenRepairAsync(recorder);
        var historyBefore = root.ComponentHistory.Count;
        _demo.BumpVersion(form.Repair.Id);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(form.HasConflict);
        Assert.Contains("Reload", form.ErrorMessage);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
        Assert.Equal(historyBefore, root.ComponentHistory.Count);

        await form.ReloadLatestCommand.ExecuteAsync(null);
        Assert.False(form.HasConflict);
        Assert.Equal("\"2\"", form.Repair.ETag);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.Equal(["\"1\"", "\"2\""], recorder.ETags);
        Assert.NotEqual(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal(historyBefore + 1, root.ComponentHistory.Count);
    }

    [Fact]
    public async Task Retry_after_network_failure_reuses_the_idempotency_key()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (_, form) = await OpenRepairAsync(recorder);
        _demo.NextError = new ApiError(ApiErrorKind.Network);

        await form.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Equal(2, recorder.Keys.Count);
        Assert.Equal(recorder.Keys[0], recorder.Keys[1]);
        Assert.Equal(2, _demo.WriteCount); // open repair + one recorded change
    }

    [Fact]
    public async Task Part_already_installed_elsewhere_is_rejected_with_reason_and_nothing_is_recorded()
    {
        var (root, form) = await OpenRepairAsync();
        form.InstalledSerial = DemoAssetRepairApi.DesktopSsdSerial;
        var historyBefore = root.ComponentHistory.Count;

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Contains("already recorded in another asset", form.ErrorMessage);
        Assert.False(form.HasConflict);
        Assert.False(form.IsReadOnly);
        Assert.Equal(1, _demo.WriteCount); // only the repair open
        Assert.Equal(historyBefore, root.ComponentHistory.Count);
        Assert.Contains(root.Components, c => c.Serial == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.Equal(DemoAssetRepairApi.DesktopSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Forbidden_makes_the_form_read_only_and_keeps_input()
    {
        var (_, form) = await OpenRepairAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(form.IsReadOnly);
        Assert.False(form.CanEdit);
        Assert.False(form.SubmitCommand.CanExecute(null));
        Assert.Contains("Read-only", form.BlockedReason);
        form.AddVerificationCommand.Execute(null);
        Assert.Empty(form.Verification);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Unauthorized_on_submit_marks_the_session_expired_and_keeps_input()
    {
        var (_, form) = await OpenRepairAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Fact]
    public async Task Verification_entries_start_unrecorded_and_partial_entries_block_submission()
    {
        var (_, form) = await OpenRepairAsync();
        form.AddVerificationCommand.Execute(null);
        var row = form.Verification.Single();

        Assert.Equal(VerificationResult.NotRecorded, row.Result);
        Assert.True(form.SubmitCommand.CanExecute(null)); // a blank row is ignored

        row.Check = "Boots to OS";
        Assert.False(form.SubmitCommand.CanExecute(null));
        Assert.Contains("verification entry 1", form.BlockedReason);

        row.Result = VerificationResult.Passed;
        row.Evidence = "Reached sign-in screen twice";
        Assert.True(form.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task Only_the_technician_entered_verification_facts_are_sent()
    {
        var recorder = new RecordingAssetApi(_demo);
        var (_, form) = await OpenRepairAsync(recorder);
        form.AddVerificationCommand.Execute(null);
        form.AddVerificationCommand.Execute(null); // left blank: not sent, not ticked
        form.Verification[0].Check = "Drive detected";
        form.Verification[0].Result = VerificationResult.Failed;
        form.Verification[0].Evidence = "Not listed on first boot";

        await form.SubmitCommand.ExecuteAsync(null);

        var sent = Assert.Single(recorder.Changes).Verification;
        Assert.Equal([new VerificationFact("Drive detected", VerificationResult.Failed, "Not listed on first boot")], sent);
    }

    [Fact]
    public async Task Category_mismatch_is_a_hint_that_never_blocks()
    {
        var (_, form) = await OpenRepairAsync();
        form.InstalledCategory = "HDD";

        Assert.NotNull(form.CategoryHint);
        Assert.Null(form.BlockedReason);
        Assert.True(form.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task Missing_part_fields_block_submission_and_send_nothing()
    {
        var (_, form) = await OpenRepairAsync();
        form.InstalledSerial = "  ";

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.NotNull(form.BlockedReason);
        Assert.Equal(0, _demo.ComponentChangeCalls);
    }

    [Fact]
    public async Task Late_write_refresh_never_overwrites_an_asset_opened_meanwhile()
    {
        var (root, form) = await OpenRepairAsync();
        var release = new TaskCompletionSource();
        _demo.Gate = release.Task;
        var write = form.SubmitCommand.ExecuteAsync(null);

        await root.OpenWorkItemCommand.ExecuteAsync(root.WorkItems[1]);
        release.SetResult();
        await write;

        Assert.Equal(DemoAssetRepairApi.DesktopTag, root.Asset!.Key);
        Assert.DoesNotContain(root.Components, c => c.Serial == DemoAssetRepairApi.SpareSsdSerial);
        Assert.Empty(root.ComponentHistory);
    }
}

/// <summary>Records what the component-change command sends while delegating to the demo adapter.</summary>
internal sealed class RecordingAssetApi(DemoAssetRepairApi inner) : IAssetRepairApi
{
    public List<string> Keys { get; } = [];

    public List<string> ETags { get; } = [];

    public List<ComponentChange> Changes { get; } = [];

    public Task<ApiResult<IReadOnlyList<RepairWorkItem>>> ListRepairWorkAsync(CancellationToken ct) => inner.ListRepairWorkAsync(ct);

    public Task<ApiResult<InternalAssetDetail>> GetAssetAsync(InternalAssetKey asset, CancellationToken ct) => inner.GetAssetAsync(asset, ct);

    public Task<ApiResult<RepairRecord>> OpenRepairAsync(Guid ticketId, InternalAssetKey asset, string idempotencyKey, CancellationToken ct) =>
        inner.OpenRepairAsync(ticketId, asset, idempotencyKey, ct);

    public Task<ApiResult<RepairRecord>> GetRepairAsync(Guid repairId, CancellationToken ct) => inner.GetRepairAsync(repairId, ct);

    public Task<ApiResult<RepairRecord>> RecordComponentChangeAsync(Guid repairId, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct)
    {
        Keys.Add(idempotencyKey);
        ETags.Add(etag);
        Changes.Add(change);
        return inner.RecordComponentChangeAsync(repairId, change, etag, idempotencyKey, ct);
    }
}
