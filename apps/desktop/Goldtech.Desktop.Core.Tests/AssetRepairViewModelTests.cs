using System.Net;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Tests;

// SPEC-003 root view model against the DEMO adapter, which imitates the PUBLISHED asset contract with synthetic data.
// Not backend evidence: the real adapter has its own contract-checked tests and integration tests.
[Trait("Kind", "Mock")]
public class AssetRepairViewModelTests
{
    private readonly DemoAssetRepairApi _demo = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private async Task<AssetRepairViewModel> OpenAsync(InternalAssetId id)
    {
        var vm = new AssetRepairViewModel(_demo, _session);
        await vm.LoadAssetsCommand.ExecuteAsync(null);
        await vm.OpenAssetCommand.ExecuteAsync(vm.Assets.Single(a => a.Asset.Id == id));
        return vm;
    }

    [Fact]
    public void Demo_module_is_marked_demo_and_carries_the_asset_view_model()
    {
        var module = AssetRepairModule.Create(demo: true, TestSupport.SignedInTechnician(), http: null);

        Assert.Equal(CapabilityState.Demo, module.Capability.State);
        Assert.Contains("DEMO", module.Capability.Reason);
        Assert.IsType<AssetRepairViewModel>(module.Content);
    }

    [Fact]
    public void Real_mode_without_an_api_client_is_unavailable_and_never_demo()
    {
        var module = AssetRepairModule.Create(demo: false, TestSupport.SignedInTechnician(), http: null);

        Assert.Equal(ModuleKind.Assets, module.Kind);
        Assert.Equal(CapabilityState.Unavailable, module.Capability.State);
        Assert.Equal("API client not configured", module.Capability.Reason);
        Assert.IsType<UnavailableModuleViewModel>(module.Content);
    }

    [Fact]
    public async Task Real_mode_with_an_api_client_is_available_and_reads_the_api_not_demo_rows()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var module = AssetRepairModule.Create(demo: false, TestSupport.SignedInTechnician(), StubHandler.Client(handler));

        Assert.Equal(CapabilityState.Available, module.Capability.State);
        var vm = Assert.IsType<AssetRepairViewModel>(module.Content);
        await vm.LoadAssetsCommand.ExecuteAsync(null);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/v1/assets?limit=50", request.PathAndQuery);
        Assert.Empty(vm.Assets);
        Assert.False(vm.AssetsLoaded);
        Assert.NotNull(vm.ErrorMessage);
        Assert.DoesNotContain("DEMO", vm.ErrorMessage);
    }

    [Fact]
    public async Task Scoped_list_shows_assigned_and_custody_assets_and_marks_which_are_yours_to_change()
    {
        var vm = new AssetRepairViewModel(_demo, _session);

        await vm.LoadAssetsCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.Assets.Count); // the hidden asset belongs to another technician only
        Assert.DoesNotContain(vm.Assets, a => a.Asset.ServiceTag == DemoAssetRepairApi.HiddenTag);
        Assert.True(vm.Assets.Single(a => a.Asset.ServiceTag == DemoAssetRepairApi.LaptopTag).IsAssignedToYou);
        var custody = vm.Assets.Single(a => a.Asset.ServiceTag == DemoAssetRepairApi.CustodyTag);
        Assert.False(custody.IsAssignedToYou);
        Assert.Contains("Read-only", custody.Access);
        Assert.False(vm.ShowEmptyList);
    }

    [Fact]
    public async Task Opening_an_assigned_asset_shows_identity_components_and_histories_with_the_write_form()
    {
        var vm = await OpenAsync(DemoAssetRepairApi.LaptopId);

        Assert.Equal(DemoAssetRepairApi.LaptopTag, vm.Asset!.ServiceTag);
        Assert.Equal("\"1\"", vm.Asset.ETag);
        Assert.Equal(["DIMM1", "M.2-1"], vm.Components.Select(c => c.Slot));
        Assert.Contains(vm.Components, c => c.SerialNumber == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.Contains(vm.AssetHistory, h => h.Action == "register");
        Assert.True(vm.HasChange);
        Assert.False(vm.IsReadOnly);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Asset_not_assigned_to_the_user_is_read_only_with_no_write_form()
    {
        var vm = await OpenAsync(DemoAssetRepairApi.CustodyId);

        Assert.True(vm.HasAsset);
        Assert.False(vm.HasChange);
        Assert.True(vm.IsReadOnly);
        Assert.Contains("not assigned to you", vm.ReadOnlyReason);
    }

    [Fact]
    public async Task Assets_are_read_only_when_the_signed_in_user_is_not_the_assigned_technician()
    {
        var other = TestSupport.SignedInTechnician(Guid.NewGuid());
        var vm = new AssetRepairViewModel(_demo, other);
        await vm.LoadAssetsCommand.ExecuteAsync(null);
        Assert.All(vm.Assets, a => Assert.False(a.IsAssignedToYou));

        await vm.OpenAssetCommand.ExecuteAsync(vm.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));
        Assert.True(vm.IsReadOnly);
        Assert.False(vm.HasChange);

        var anonymous = new AssetRepairViewModel(_demo); // identity unknown: fail closed
        await anonymous.LoadAssetsCommand.ExecuteAsync(null);
        await anonymous.OpenAssetCommand.ExecuteAsync(anonymous.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));
        Assert.True(anonymous.IsReadOnly);
        Assert.False(anonymous.HasChange);
    }

    [Fact]
    public async Task A_requester_style_session_without_the_technician_role_never_gets_the_form()
    {
        var session = TestSupport.SignedInTechnician(DemoTicketApi.TechnicianId, "Requester");
        var vm = new AssetRepairViewModel(_demo, session);
        await vm.LoadAssetsCommand.ExecuteAsync(null);

        await vm.OpenAssetCommand.ExecuteAsync(vm.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));

        Assert.False(vm.HasChange);
        Assert.True(vm.IsReadOnly);
    }

    [Fact]
    public async Task Service_tag_lookup_matches_case_insensitively_and_opens_the_asset()
    {
        var vm = new AssetRepairViewModel(_demo, _session) { ServiceTagQuery = "  gt-demo-0002 " };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(DemoAssetRepairApi.DesktopId, vm.Asset!.Id);
        Assert.True(vm.HasChange);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Unknown_or_inaccessible_tag_shows_a_message_that_never_repeats_the_tag()
    {
        var vm = new AssetRepairViewModel(_demo, _session) { ServiceTagQuery = DemoAssetRepairApi.HiddenTag };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.False(vm.HasAsset);
        Assert.False(vm.HasChange);
        Assert.Contains("No asset with that service tag is available to you", vm.ErrorMessage);
        Assert.DoesNotContain(DemoAssetRepairApi.HiddenTag, vm.ErrorMessage);
    }

    [Fact]
    public async Task Empty_lookup_sends_nothing_and_asks_for_a_tag()
    {
        var vm = new AssetRepairViewModel(_demo, _session) { ServiceTagQuery = "   " };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.False(vm.HasAsset);
        Assert.Contains("service tag", vm.ErrorMessage);
    }

    [Fact]
    public async Task Qr_token_lookup_resolves_through_the_qr_route_and_clears_the_token_from_the_box()
    {
        var vm = new AssetRepairViewModel(_demo, _session) { ServiceTagQuery = $" {DemoAssetRepairApi.LaptopQrToken.ToLowerInvariant()} " };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(DemoAssetRepairApi.LaptopId, vm.Asset!.Id);
        Assert.Equal(string.Empty, vm.ServiceTagQuery);
        Assert.Null(vm.ErrorMessage);
        Assert.True(vm.HasChange);
    }

    [Fact]
    public async Task Unknown_qr_token_is_not_found_and_neither_box_nor_message_keeps_the_token()
    {
        var token = new string('A', 64);
        var vm = new AssetRepairViewModel(_demo, _session) { ServiceTagQuery = token };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.False(vm.HasAsset);
        Assert.Equal(string.Empty, vm.ServiceTagQuery);
        Assert.DoesNotContain(token, vm.ErrorMessage);
        Assert.Contains("not found", vm.ErrorMessage);
    }

    [Fact]
    public async Task Tag_lookup_is_bounded_and_reports_that_absence_is_unproven()
    {
        var api = new ScriptedAssetApi { PagesForever = true };
        var vm = new AssetRepairViewModel(api, _session) { ServiceTagQuery = "GT-NOT-HERE" };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(AssetLookup.MaxPages, api.ListCalls);
        Assert.False(vm.HasAsset);
        Assert.Contains("was not found in the first", vm.ErrorMessage);
        Assert.DoesNotContain("GT-NOT-HERE", vm.ErrorMessage);
    }

    [Fact]
    public async Task Tag_lookup_follows_cursors_until_the_tag_is_found()
    {
        var api = new ScriptedAssetApi { MatchOnPage = 3 };
        var vm = new AssetRepairViewModel(api, _session) { ServiceTagQuery = ScriptedAssetApi.Tag };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(3, api.ListCalls);
        Assert.Equal(ScriptedAssetApi.Tag, vm.Asset!.ServiceTag);
    }

    [Fact]
    public async Task Load_more_appends_the_next_page_using_the_server_cursor()
    {
        var api = new ScriptedAssetApi { MatchOnPage = 99, PageLimit = 2 };
        var vm = new AssetRepairViewModel(api, _session);

        await vm.LoadAssetsCommand.ExecuteAsync(null);
        Assert.True(vm.HasMoreAssets);
        Assert.Single(vm.Assets);
        await vm.LoadMoreAssetsCommand.ExecuteAsync(null);

        Assert.Equal(2, vm.Assets.Count);
        Assert.False(vm.HasMoreAssets);
        Assert.Equal(api.IssuedCursors[0], api.CursorsSeen[1]);
    }

    [Fact]
    public async Task Empty_server_list_says_so_instead_of_looking_unloaded()
    {
        var vm = new AssetRepairViewModel(new ScriptedAssetApi { Empty = true }, _session);

        await vm.LoadAssetsCommand.ExecuteAsync(null);

        Assert.True(vm.AssetsLoaded);
        Assert.True(vm.ShowEmptyList);
    }

    [Fact]
    public void Asset_contract_addresses_assets_only_through_the_internal_asset_id_type()
    {
        Assert.Equal(typeof(InternalAssetId), typeof(InternalAsset).GetProperty(nameof(InternalAsset.Id))!.PropertyType);
        Assert.Equal(typeof(InternalAssetId), typeof(IAssetRepairApi).GetMethod(nameof(IAssetRepairApi.GetAssetAsync))!.GetParameters()[0].ParameterType);
        Assert.Equal(typeof(InternalAssetId), typeof(IAssetRepairApi).GetMethod(nameof(IAssetRepairApi.RecordComponentChangeAsync))!.GetParameters()[0].ParameterType);
        Assert.Throws<ArgumentException>(() => new InternalAssetId(Guid.Empty));
    }

    [Fact]
    public void The_asset_model_does_not_carry_the_asset_admin_qr_token()
    {
        Assert.DoesNotContain(typeof(InternalAsset).GetProperties(), p => p.Name.Contains("Qr", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Late_asset_result_never_overwrites_a_newer_selection()
    {
        var vm = new AssetRepairViewModel(_demo, _session);
        await vm.LoadAssetsCommand.ExecuteAsync(null);
        var release = new TaskCompletionSource();
        _demo.ReadGate = release.Task;
        var first = vm.OpenAssetCommand.ExecuteAsync(vm.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId)); // held by the server

        _demo.ReadGate = null;
        await vm.OpenAssetCommand.ExecuteAsync(vm.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.DesktopId)); // answered at once
        release.SetResult();
        await first;

        Assert.Equal(DemoAssetRepairApi.DesktopId, vm.Asset!.Id);
        Assert.DoesNotContain(vm.Components, c => c.SerialNumber == DemoAssetRepairApi.LaptopSsdSerial);
        Assert.Equal(DemoAssetRepairApi.DesktopId, vm.Change!.Asset.Id);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task Cancelled_load_shows_nothing_and_stops_loading()
    {
        var vm = new AssetRepairViewModel(_demo, _session);
        await vm.LoadAssetsCommand.ExecuteAsync(null);
        var release = new TaskCompletionSource();
        _demo.ReadGate = release.Task;
        var load = vm.OpenAssetCommand.ExecuteAsync(vm.Assets[0]);
        Assert.True(vm.CancelLoadCommand.CanExecute(null));

        vm.CancelLoadCommand.Execute(null);
        release.SetResult();
        await load;

        Assert.False(vm.HasAsset);
        Assert.False(vm.IsLoading);
        Assert.Equal("Cancelled.", vm.ErrorMessage);
    }

    [Fact]
    public async Task Failed_record_lists_never_leave_an_asset_beside_empty_looking_lists()
    {
        var api = new ScriptedAssetApi { RecordsError = new ApiError(ApiErrorKind.Server, Code: "http_500") };
        var vm = new AssetRepairViewModel(api, _session) { ServiceTagQuery = ScriptedAssetApi.Tag };

        await vm.LookUpCommand.ExecuteAsync(null);

        Assert.False(vm.HasAsset);
        Assert.False(vm.HasChange);
        Assert.NotNull(vm.ErrorMessage);
    }

    [Fact]
    public async Task Forbidden_read_makes_the_module_read_only_with_the_server_reason()
    {
        var vm = await OpenAsync(DemoAssetRepairApi.LaptopId);
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden, CorrelationId: "corr-1");

        await vm.RefreshAssetCommand.ExecuteAsync(null);

        Assert.True(vm.IsReadOnly);
        Assert.Contains("(ref corr-1)", vm.ErrorMessage);
        Assert.True(vm.Change!.IsReadOnly);
        Assert.False(vm.Change.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task Unauthorized_marks_the_session_expired()
    {
        var vm = await OpenAsync(DemoAssetRepairApi.LaptopId);
        _demo.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await vm.RefreshAssetCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
    }

    [Fact]
    public async Task Refresh_keeps_the_typed_input_and_takes_the_newer_etag()
    {
        var vm = await OpenAsync(DemoAssetRepairApi.LaptopId);
        vm.Change!.InstalledCategory = "RAM";
        vm.Change.Notes = "typed";
        _demo.BumpVersion(DemoAssetRepairApi.LaptopId);

        await vm.RefreshAssetCommand.ExecuteAsync(null);

        Assert.Equal("\"2\"", vm.Asset!.ETag);
        Assert.Equal("\"2\"", vm.Change.Asset.ETag);
        Assert.Equal("RAM", vm.Change.InstalledCategory);
        Assert.Equal("typed", vm.Change.Notes);
    }

    [Fact]
    public async Task Selecting_another_asset_discards_the_open_form()
    {
        var vm = await OpenAsync(DemoAssetRepairApi.LaptopId);
        vm.Change!.Notes = "typed";

        await vm.OpenAssetCommand.ExecuteAsync(vm.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.DesktopId));

        Assert.Equal(DemoAssetRepairApi.DesktopId, vm.Asset!.Id);
        Assert.Equal(string.Empty, vm.Change!.Notes);
    }

    [Fact]
    public async Task Reset_on_sign_out_drops_every_record_and_unsaved_input()
    {
        var vm = await OpenAsync(DemoAssetRepairApi.LaptopId);
        vm.Change!.Notes = "typed";
        vm.ServiceTagQuery = "GT-DEMO-0002";

        ((IModuleReset)vm).Reset();

        Assert.False(vm.HasAsset);
        Assert.False(vm.HasChange);
        Assert.Empty(vm.Assets);
        Assert.Empty(vm.Components);
        Assert.Empty(vm.ComponentChanges);
        Assert.Empty(vm.AssetHistory);
        Assert.Empty(vm.Inspections);
        Assert.Equal(string.Empty, vm.ServiceTagQuery);
        Assert.False(vm.AssetsLoaded);
        Assert.False(vm.IsReadOnly);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Reset_discards_an_answer_that_arrives_afterwards()
    {
        var vm = new AssetRepairViewModel(_demo, _session);
        await vm.LoadAssetsCommand.ExecuteAsync(null);
        var release = new TaskCompletionSource();
        _demo.ReadGate = release.Task;
        var load = vm.OpenAssetCommand.ExecuteAsync(vm.Assets[0]);

        ((IModuleReset)vm).Reset();
        release.SetResult();
        await load;

        Assert.False(vm.HasAsset);
        Assert.False(vm.HasChange);
        Assert.Empty(vm.Components);
    }
}

/// <summary>Scripted port for paging and failure paths the demo adapter does not model.</summary>
internal sealed class ScriptedAssetApi : IAssetRepairApi
{
    public const string Tag = "GT-AST-000777";

    public bool PagesForever { get; init; }

    public bool Empty { get; init; }

    public int MatchOnPage { get; init; } = 1;

    public int PageLimit { get; init; } = int.MaxValue;

    public ApiError? RecordsError { get; init; }

    public int ListCalls { get; private set; }

    public List<Guid?> CursorsSeen { get; } = [];

    public List<Guid> IssuedCursors { get; } = [];

    public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? after, int limit, CancellationToken ct)
    {
        ListCalls++;
        CursorsSeen.Add(after);
        if (Empty)
        {
            return Task.FromResult(ApiResult<AssetListPage>.Ok(new AssetListPage([], null)));
        }

        var item = Make(ListCalls == MatchOnPage ? Tag : $"GT-AST-{ListCalls:D6}", ListCalls);
        var more = PagesForever || ListCalls < Math.Min(MatchOnPage, PageLimit);
        Guid? cursor = more ? Guid.NewGuid() : null;
        if (cursor is { } issued)
        {
            IssuedCursors.Add(issued);
        }

        return Task.FromResult(ApiResult<AssetListPage>.Ok(new AssetListPage([item], cursor)));
    }

    public Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct) =>
        Task.FromResult(ApiResult<InternalAsset>.Ok(Make(Tag, 1) with { Id = id }));

    public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct) =>
        Task.FromResult(ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found")));

    public Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct) =>
        Task.FromResult(RecordsError is { } error ? ApiResult<AssetRecords>.Fail(error) : ApiResult<AssetRecords>.Ok(new AssetRecords([], [], [], [], false)));

    public Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct) =>
        throw new NotSupportedException("The scripted port is read-only.");

    private static InternalAsset Make(string tag, int n) => new(
        new InternalAssetId(new Guid(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1])), tag, "Synthetic", "spec", "Observed functional", "Lab",
        null, DemoTicketApi.TechnicianId, 1, DateTimeOffset.UnixEpoch, "\"1\"");
}
