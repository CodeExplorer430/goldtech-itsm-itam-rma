using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Tests;

// SPEC-003 against the DEMO adapter for the PROPOSED (issue #8) contract. Synthetic data; not backend evidence.
[Trait("Kind", "Mock")]
public class AssetRepairViewModelTests
{
    private readonly DemoAssetRepairApi _demo = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private async Task<AssetRepairViewModel> OpenWorkAsync(int index = 0)
    {
        var vm = new AssetRepairViewModel(_demo, _session);
        await vm.LoadWorkCommand.ExecuteAsync(null);
        await vm.OpenWorkItemCommand.ExecuteAsync(vm.WorkItems[index]);
        return vm;
    }

    [Fact]
    public void Real_mode_module_is_unavailable_with_the_existing_reason_and_no_content()
    {
        var module = AssetRepairModule.Create(demo: false);

        Assert.Equal(ModuleKind.Assets, module.Kind);
        Assert.Equal(CapabilityState.Unavailable, module.Capability.State);
        Assert.Equal("The backend has not published asset or repair endpoints yet (contract request: issue 8).", module.Capability.Reason);
        Assert.IsType<UnavailableModuleViewModel>(module.Content);
    }

    [Fact]
    public void Demo_mode_module_is_marked_demo_and_carries_the_repair_view_model()
    {
        var module = AssetRepairModule.Create(demo: true);

        Assert.Equal(CapabilityState.Demo, module.Capability.State);
        Assert.Contains("DEMO", module.Capability.Reason);
        Assert.IsType<AssetRepairViewModel>(module.Content);
    }

    [Fact]
    public async Task Opening_work_shows_asset_identity_components_and_histories_read_only()
    {
        var vm = await OpenWorkAsync();

        Assert.Equal(2, vm.WorkItems.Count);
        Assert.Equal(DemoAssetRepairApi.LaptopTag, vm.Asset!.Key);
        Assert.Equal("Demo user A", vm.Asset.AssignedUserLabel);
        Assert.Contains(vm.Components, c => c.Serial == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.Single(vm.ComponentHistory);
        Assert.Single(vm.MaintenanceHistory);
        Assert.Contains(DemoTicketApi.AssignedTicketId.ToString("N")[..8], vm.OpenRepairHint);
        Assert.True(vm.OpenRepairCommand.CanExecute(null));
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Service_tag_lookup_is_read_only_and_cannot_open_a_repair()
    {
        var vm = new AssetRepairViewModel(_demo, _session) { ServiceTagQuery = " GT-DEMO-0002 " };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(DemoAssetRepairApi.DesktopTag, vm.Asset!.Key);
        Assert.Null(vm.ActiveWork);
        Assert.False(vm.OpenRepairCommand.CanExecute(null));
        Assert.Contains("Read-only lookup", vm.OpenRepairHint);
    }

    [Fact]
    public async Task Customer_product_identifier_is_never_selected_as_an_internal_asset()
    {
        var vm = new AssetRepairViewModel(_demo, _session) { ServiceTagQuery = DemoAssetRepairApi.CustomerProductSerial };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.False(vm.HasAsset);
        Assert.Contains("not a Goldtech internal asset", vm.ErrorMessage);
        Assert.False(vm.OpenRepairCommand.CanExecute(null));
    }

    [Fact]
    public void Repair_contract_addresses_assets_only_through_the_internal_asset_key_type()
    {
        Assert.Equal(typeof(InternalAssetKey), typeof(RepairRecord).GetProperty(nameof(RepairRecord.Asset))!.PropertyType);
        Assert.Equal(typeof(InternalAssetKey), typeof(RepairWorkItem).GetProperty(nameof(RepairWorkItem.Asset))!.PropertyType);
        Assert.Equal(typeof(InternalAssetKey), typeof(IAssetRepairApi).GetMethod(nameof(IAssetRepairApi.GetAssetAsync))!.GetParameters()[0].ParameterType);
        Assert.Equal(typeof(InternalAssetKey), typeof(IAssetRepairApi).GetMethod(nameof(IAssetRepairApi.OpenRepairAsync))!.GetParameters()[1].ParameterType);
        Assert.Throws<ArgumentException>(() => new InternalAssetKey("  "));
    }

    [Fact]
    public async Task Empty_lookup_sends_nothing_and_asks_for_a_tag()
    {
        var vm = new AssetRepairViewModel(_demo, _session);

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.False(vm.HasAsset);
        Assert.Contains("service tag", vm.ErrorMessage);
    }

    [Fact]
    public async Task Late_asset_result_never_overwrites_a_newer_selection()
    {
        var vm = new AssetRepairViewModel(_demo, _session);
        await vm.LoadWorkCommand.ExecuteAsync(null);
        var release = new TaskCompletionSource();
        _demo.ReadGate = release.Task;
        var first = vm.OpenWorkItemCommand.ExecuteAsync(vm.WorkItems[0]); // laptop, held by the server

        _demo.ReadGate = null;
        await vm.OpenWorkItemCommand.ExecuteAsync(vm.WorkItems[1]); // desktop, answered at once
        release.SetResult();
        await first;

        Assert.Equal(DemoAssetRepairApi.DesktopTag, vm.Asset!.Key);
        Assert.Equal(vm.WorkItems[1], vm.ActiveWork);
        Assert.DoesNotContain(vm.Components, c => c.Serial == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Cancelled_load_shows_nothing_and_stops_loading()
    {
        var vm = new AssetRepairViewModel(_demo, _session);
        await vm.LoadWorkCommand.ExecuteAsync(null);
        var release = new TaskCompletionSource();
        _demo.ReadGate = release.Task;
        var load = vm.OpenWorkItemCommand.ExecuteAsync(vm.WorkItems[0]);
        Assert.True(vm.CancelLoadCommand.CanExecute(null));

        vm.CancelLoadCommand.Execute(null);
        release.SetResult();
        await load;

        Assert.False(vm.HasAsset);
        Assert.False(vm.IsLoading);
        Assert.Equal("Cancelled.", vm.ErrorMessage);
    }

    [Fact]
    public async Task Opening_a_repair_twice_returns_the_same_open_record()
    {
        var vm = await OpenWorkAsync();

        await vm.OpenRepairCommand.ExecuteAsync(null);
        var first = vm.Change!.Repair.Id;
        await vm.OpenRepairCommand.ExecuteAsync(null);

        Assert.Equal(first, vm.Change!.Repair.Id);
        Assert.Equal(1, _demo.WriteCount);
        Assert.Single(vm.Repairs);
        Assert.Equal(DemoTicketApi.AssignedTicketId, vm.Change.Repair.TicketId);
        Assert.Equal(DemoAssetRepairApi.LaptopTag, vm.Change.Repair.Asset);
    }

    [Fact]
    public async Task Forbidden_open_makes_the_module_read_only()
    {
        var vm = await OpenWorkAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden, CorrelationId: "corr-1");

        await vm.OpenRepairCommand.ExecuteAsync(null);

        Assert.True(vm.IsReadOnly);
        Assert.False(vm.HasChange);
        Assert.False(vm.OpenRepairCommand.CanExecute(null));
        Assert.Contains("(ref corr-1)", vm.ErrorMessage);
    }

    [Fact]
    public async Task Unauthorized_marks_the_session_expired()
    {
        var vm = await OpenWorkAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await vm.OpenRepairCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.False(vm.HasChange);
    }

    [Fact]
    public async Task Selecting_another_asset_discards_the_open_form()
    {
        var vm = await OpenWorkAsync();
        await vm.OpenRepairCommand.ExecuteAsync(null);
        vm.Change!.Notes = "typed";

        await vm.OpenWorkItemCommand.ExecuteAsync(vm.WorkItems[1]);

        Assert.False(vm.HasChange);
        Assert.Equal(DemoAssetRepairApi.DesktopTag, vm.Asset!.Key);
    }
}
