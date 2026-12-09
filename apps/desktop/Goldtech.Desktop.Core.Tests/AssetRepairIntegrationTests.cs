using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// REAL composed-backend scenarios (opt-in, GOLDTECH_IT_COMPOSED=1) for SPEC-003. They drive the real <see cref="HttpAssetRepairApi"/>
/// and the real view models against the frozen candidate with synthetic accounts and assets; other roles' writes (registration,
/// assignment, custody, QR token, inspections) are done only in test setup. Evidence for this contract revision only.
/// </summary>
[Trait("Kind", "Integration")]
public class AssetRepairIntegrationTests(BackendFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(fx.Composed, "Set GOLDTECH_IT_COMPOSED=1 with the composed backend (tools/composed-backend.sh) to run these checks.");

    private static AssetRepairViewModel Vm(Account who) => new(new HttpAssetRepairApi(who.Http), who.Session);

    private static async Task<AssetRepairViewModel> OpenByTagAsync(Account who, ComposedSetup.SeededAsset asset)
    {
        var vm = Vm(who);
        vm.ServiceTagQuery = asset.ServiceTag;
        await vm.LookUpCommand.ExecuteAsync(null);
        return vm;
    }

    private static async Task InstallAsync(ComponentChangeViewModel form, string category, string serial, string slot)
    {
        form.InstalledCategory = category;
        form.InstalledSerial = serial;
        form.Slot = slot;
        form.Notes = "Synthetic bench note; no test performed.";
        await form.SubmitCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task Assigned_technician_looks_up_by_tag_and_sees_the_asset_detail()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "lookup");

        var vm = await OpenByTagAsync(fx.Technician, asset);

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(asset.Id, vm.Asset!.Id.Value);
        Assert.Equal(asset.ServiceTag, vm.Asset.ServiceTag);
        Assert.Equal("Synthetic lookup", vm.Asset.Description);
        Assert.Equal(fx.Technician.User.Id, vm.Asset.TechnicianId);
        Assert.Equal($"\"{vm.Asset.Version}\"", vm.Asset.ETag);
        Assert.Empty(vm.Components);
        Assert.Contains(vm.AssetHistory, h => h.Action == "register");
        Assert.Contains(vm.AssetHistory, h => h.Action == "technician_assignment");
        Assert.True(vm.HasChange);
        Assert.False(vm.IsReadOnly);
        Assert.False(vm.ListsTruncated);
    }

    [Fact]
    public async Task The_scoped_asset_list_contains_the_assigned_asset_and_marks_it_writable()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "list");
        var vm = Vm(fx.Technician);

        await vm.LoadAssetsCommand.ExecuteAsync(null);
        for (var guard = 0; guard < 60 && vm.Assets.All(a => a.Asset.Id.Value != asset.Id) && vm.HasMoreAssets; guard++)
        {
            await vm.LoadMoreAssetsCommand.ExecuteAsync(null);
        }

        var row = vm.Assets.Single(a => a.Asset.Id.Value == asset.Id);
        Assert.True(row.IsAssignedToYou);
        var me = fx.Technician.User.Id;
        Assert.All(vm.Assets, a => Assert.True(a.Asset.TechnicianId == me || a.Asset.CustodianId == me)); // the server scopes the list
        await vm.OpenAssetCommand.ExecuteAsync(row);
        Assert.Equal(asset.Id, vm.Asset!.Id.Value);
        Assert.True(vm.HasChange);
    }

    [Fact]
    public async Task Installing_a_new_component_into_an_empty_slot_records_one_change_and_moves_the_etag()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "install");
        var vm = await OpenByTagAsync(fx.Technician, asset);
        var etagBefore = vm.Asset!.ETag;
        var serial = AssetSetup.UniqueSerial();

        await InstallAsync(vm.Change!, "Memory", serial, "dimm1");

        Assert.Null(vm.Change!.ErrorMessage);
        Assert.NotNull(vm.Change.StatusMessage);
        var part = Assert.Single(vm.Components);
        Assert.Equal(("DIMM1", "Memory", serial), (part.Slot, part.Category, part.SerialNumber)); // the server normalizes the slot
        var change = Assert.Single(vm.ComponentChanges);
        Assert.Equal(ComponentChangeKind.Installation, change.Kind);
        Assert.Equal(fx.Technician.User.Id, change.ActorId);
        Assert.Contains($"Installed part: Memory; serial {serial}; slot dimm1", change.Notes);
        Assert.Contains("Technician notes:\nSynthetic bench note; no test performed.", change.Notes);
        Assert.NotEqual(etagBefore, vm.Asset.ETag);
        Assert.Equal(vm.Asset.ETag, vm.Change.Asset.ETag);
        Assert.Contains(vm.AssetHistory, h => h.Action == "component_change");
        Assert.Equal(1, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task Installing_into_an_occupied_slot_is_refused_and_nothing_is_written()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "occupied");
        var vm = await OpenByTagAsync(fx.Technician, asset);
        await InstallAsync(vm.Change!, "Memory", AssetSetup.UniqueSerial(), "DIMM1");
        Assert.Null(vm.Change!.ErrorMessage);
        var second = AssetSetup.UniqueSerial();

        await InstallAsync(vm.Change, "Memory", second, "DIMM1");

        Assert.Contains("already holds an installed part", vm.Change.ErrorMessage);
        Assert.True(vm.Change.HasConflict);
        Assert.Equal(second, vm.Change.InstalledSerial); // input kept
        Assert.Single(vm.Components);
        Assert.Equal(1, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task Replacing_a_component_removes_the_existing_installation_and_installs_the_new_one_atomically()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "replace");
        var vm = await OpenByTagAsync(fx.Technician, asset);
        var oldSerial = AssetSetup.UniqueSerial();
        await InstallAsync(vm.Change!, "Memory", oldSerial, "DIMM1");
        var removedInstallation = Assert.Single(vm.Components).InstallationId;
        var newSerial = AssetSetup.UniqueSerial();
        var form = vm.Change!;

        form.SelectedRemoval = vm.Components.Single();
        form.RemovedCondition = "Intermittent errors under memory test";
        form.InstalledCategory = "Memory";
        form.InstalledSerial = newSerial;
        form.AddVerificationCommand.Execute(null);
        form.Verification[0].Check = "Module detected";
        form.Verification[0].Result = VerificationResult.Passed;
        form.Verification[0].Evidence = "Listed in firmware setup";
        Assert.Equal("DIMM1", form.Slot);
        var preview = form.NotesPreview;
        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        var current = Assert.Single(vm.Components);
        Assert.Equal(newSerial, current.SerialNumber);
        Assert.NotEqual(removedInstallation, current.InstallationId);
        Assert.Equal(2, vm.ComponentChanges.Count);
        var latest = vm.ComponentChanges[0]; // newest first
        Assert.Equal(ComponentChangeKind.Replacement, latest.Kind);
        Assert.Equal(removedInstallation, latest.RemovedInstallationId);
        Assert.Equal(preview, latest.Notes); // the previewed note is exactly what the server stored
        Assert.Contains($"Removed part: Memory; serial {oldSerial}; slot DIMM1", latest.Notes);
        Assert.Contains("- Module detected: Passed; evidence: Listed in firmware setup", latest.Notes);
        Assert.Equal(2, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task Removal_only_leaves_the_slot_empty()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "removal");
        var vm = await OpenByTagAsync(fx.Technician, asset);
        await InstallAsync(vm.Change!, "Memory", AssetSetup.UniqueSerial(), "DIMM1");
        var form = vm.Change!;

        form.SelectedRemoval = vm.Components.Single();
        form.RemovedCondition = "Removed for return";
        form.InstalledCategory = string.Empty;
        form.Slot = string.Empty;
        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.Empty(vm.Components);
        Assert.Equal(ComponentChangeKind.Removal, vm.ComponentChanges[0].Kind);
    }

    [Fact]
    public async Task An_identical_retry_with_the_same_key_replays_without_a_second_change()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "replay");
        var api = new HttpAssetRepairApi(fx.Technician.Http);
        var id = new InternalAssetId(asset.Id);
        var etag = (await api.GetAssetAsync(id, Ct)).Value!.ETag;
        var change = new ComponentChange(null, new NewComponentPart("Memory", AssetSetup.UniqueSerial()), "DIMM1", "Synthetic replay check");
        var before = await AssetSetup.CountChangesAsync(fx.Technician, asset.Id);

        var first = await api.RecordComponentChangeAsync(id, change, etag, "replay-key-1", Ct);
        var replay = await api.RecordComponentChangeAsync(id, change, etag, "replay-key-1", Ct);
        var different = await api.RecordComponentChangeAsync(id, change with { Notes = "different content" }, etag, "replay-key-1", Ct);

        Assert.True(first.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal(first.Value!.ETag, replay.Value!.ETag);
        Assert.Equal(first.Value.Version, replay.Value.Version);
        Assert.Equal("idempotency_mismatch", different.Error!.Code);
        Assert.Equal(ApiErrorKind.Rejected, different.Error.Kind);
        Assert.Equal(before + 1, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task A_lost_response_is_retried_by_the_form_with_the_same_key_and_records_exactly_once()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "lost-response");
        var lossy = new AssetSetup.LoseNextPostResponseHandler(fx.Technician.Http);
        using var client = new HttpClient(lossy) { BaseAddress = fx.Technician.Http.BaseAddress };
        var vm = new AssetRepairViewModel(new HttpAssetRepairApi(client), fx.Technician.Session) { ServiceTagQuery = asset.ServiceTag };
        await vm.LookUpCommand.ExecuteAsync(null);
        var form = vm.Change!;
        form.InstalledCategory = "Memory";
        form.InstalledSerial = AssetSetup.UniqueSerial();
        form.Slot = "DIMM1";

        lossy.LoseNextPost = true;
        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Contains("may or may not be recorded", form.ErrorMessage);
        Assert.True(form.HasConflict); // "Reload latest" is offered so the history can be checked
        Assert.Equal(1, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id)); // the server did apply it

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.Null(form.ErrorMessage);
        Assert.False(form.HasConflict);
        Assert.Equal(1, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
        Assert.Single(vm.ComponentChanges);
        Assert.Single(vm.Components);
    }

    [Fact]
    public async Task A_stale_asset_etag_gets_412_writes_nothing_and_the_reloaded_form_succeeds()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "stale");
        var vm = await OpenByTagAsync(fx.Technician, asset);
        var form = vm.Change!;
        var staleTag = vm.Asset!.ETag;
        await AssetSetup.TransferCustodyAsync(fx.AssetAdmin!, asset.Id, null); // someone else changes the asset
        var serial = AssetSetup.UniqueSerial();
        form.InstalledCategory = "Memory";
        form.InstalledSerial = serial;
        form.Slot = "DIMM1";

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.True(form.HasConflict);
        Assert.Contains("Reload the latest version", form.ErrorMessage);
        Assert.Equal(serial, form.InstalledSerial);
        Assert.Equal(0, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));

        await form.ReloadLatestCommand.ExecuteAsync(null);

        Assert.False(form.HasConflict);
        Assert.NotEqual(staleTag, form.Asset.ETag);
        Assert.Equal(serial, form.InstalledSerial);
        await form.SubmitCommand.ExecuteAsync(null);
        Assert.Null(form.ErrorMessage);
        Assert.Equal(1, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task A_second_technician_gets_404_and_no_write_controls()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "other-tech");
        var other = fx.OtherTechnician!;
        var api = new HttpAssetRepairApi(other.Http);
        var id = new InternalAssetId(asset.Id);

        var vm = await OpenByTagAsync(other, asset);
        var read = await api.GetAssetAsync(id, Ct);
        var write = await api.RecordComponentChangeAsync(id, new ComponentChange(null, new NewComponentPart("Memory", "X"), "DIMM1", "n"), "\"2\"", "other-key", Ct);

        Assert.False(vm.HasAsset);
        Assert.False(vm.HasChange);
        Assert.Contains("No asset with that service tag is available to you", vm.ErrorMessage);
        Assert.DoesNotContain(asset.ServiceTag, vm.ErrorMessage);
        Assert.Equal(ApiErrorKind.NotFound, read.Error!.Kind);
        Assert.Equal(ApiErrorKind.NotFound, write.Error!.Kind);
        Assert.Equal(0, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task A_technician_who_only_holds_custody_can_read_but_the_server_refuses_the_write()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "custody");
        var other = fx.OtherTechnician!;
        await AssetSetup.TransferCustodyAsync(fx.AssetAdmin!, asset.Id, other.User.Id);

        var vm = await OpenByTagAsync(other, asset);
        var write = await new HttpAssetRepairApi(other.Http).RecordComponentChangeAsync(
            new InternalAssetId(asset.Id), new ComponentChange(null, new NewComponentPart("Memory", "X"), "DIMM1", "n"), vm.Asset!.ETag, "custody-key", Ct);

        Assert.True(vm.HasAsset);
        Assert.True(vm.IsReadOnly);
        Assert.False(vm.HasChange);
        Assert.Contains("not assigned to you", vm.ReadOnlyReason);
        Assert.Equal(ApiErrorKind.Forbidden, write.Error!.Kind);
        Assert.Equal("technician_required", write.Error.Code);
        Assert.Equal(0, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task Asset_admin_and_supervisor_can_read_but_cannot_write_component_changes()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "roles");
        var id = new InternalAssetId(asset.Id);
        var change = new ComponentChange(null, new NewComponentPart("Memory", "X"), "DIMM1", "n");

        foreach (var who in new[] { fx.AssetAdmin!, fx.Supervisor })
        {
            var api = new HttpAssetRepairApi(who.Http);
            var head = (await api.GetAssetAsync(id, Ct)).Value!;
            var vm = Vm(who);
            await vm.OpenAssetCommand.ExecuteAsync(new AssetListItem(head, false));
            var write = await api.RecordComponentChangeAsync(id, change, head.ETag, $"role-{who.Username}", Ct);

            Assert.True(vm.HasAsset);
            Assert.True(vm.IsReadOnly);
            Assert.False(vm.HasChange);
            Assert.Equal(ApiErrorKind.Forbidden, write.Error!.Kind);
            Assert.Equal("technician_required", write.Error.Code);
        }

        Assert.Equal(0, await AssetSetup.CountChangesAsync(fx.Technician, asset.Id));
    }

    [Fact]
    public async Task Qr_token_lookup_works_for_the_assigned_technician_and_leaves_no_token_behind()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "qr");
        var token = await AssetSetup.QrTokenAsync(fx.AssetAdmin!, asset.Id);
        Assert.Equal(64, token.Length);

        var vm = Vm(fx.Technician);
        vm.ServiceTagQuery = $" {token.ToLowerInvariant()} ";
        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(asset.Id, vm.Asset!.Id.Value);
        Assert.Equal(asset.ServiceTag, vm.Asset.ServiceTag);
        Assert.Equal(string.Empty, vm.ServiceTagQuery);
        Assert.Null(vm.ErrorMessage);
        Assert.True(vm.HasChange);

        var outsider = Vm(fx.OtherTechnician!);
        outsider.ServiceTagQuery = token;
        await outsider.LookUpCommand.ExecuteAsync(null);
        Assert.False(outsider.HasAsset);
        Assert.Equal(string.Empty, outsider.ServiceTagQuery);
        Assert.DoesNotContain(token, outsider.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not found", outsider.ErrorMessage);
    }

    [Fact]
    public async Task Inspections_recorded_in_the_field_app_are_shown_read_only()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "inspection");
        await AssetSetup.AddInspectionAsync(fx.Technician, asset.Id);

        var vm = await OpenByTagAsync(fx.Technician, asset);

        var inspection = Assert.Single(vm.Inspections);
        Assert.Equal("Observed functional", inspection.ConditionObserved);
        Assert.Equal(fx.Technician.User.Id, inspection.ActorId);
        Assert.DoesNotContain(typeof(IAssetRepairApi).GetMethods(), m => m.Name.Contains("Inspect", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Real_module_composition_is_available_uses_the_api_and_never_shows_demo_rows()
    {
        Require();
        var asset = await AssetSetup.SeedAssignedAsync(fx, "composition");

        var module = AssetRepairModule.Create(demo: false, fx.Technician.Session, fx.Technician.Http);

        Assert.Equal(CapabilityState.Available, module.Capability.State);
        var vm = Assert.IsType<AssetRepairViewModel>(module.Content);
        await vm.LoadAssetsCommand.ExecuteAsync(null);
        for (var guard = 0; guard < 60 && vm.Assets.All(a => a.Asset.Id.Value != asset.Id) && vm.HasMoreAssets; guard++)
        {
            await vm.LoadMoreAssetsCommand.ExecuteAsync(null);
        }

        Assert.Contains(vm.Assets, a => a.Asset.Id.Value == asset.Id);
        Assert.DoesNotContain(vm.Assets, a => a.Asset.ServiceTag.StartsWith("GT-DEMO-", StringComparison.Ordinal));
    }
}
