using System.Xml.Linq;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Tests;

// SPEC-003: a component-change form that holds uncommitted input is never replaced silently (opening another asset, a tag or QR
// lookup, a failed lookup), the discard command is the only way to drop it besides a commit and sign-out, and a late answer for a
// form that is no longer current cannot touch the next screen. Against the DEMO adapter; not backend evidence.
public partial class AssetComponentChangeTests
{
    private async Task<(AssetRepairViewModel Root, ComponentChangeViewModel Form, RecordingAssetApi Api)> OpenCleanAsync()
    {
        var api = new RecordingAssetApi(_demo);
        var root = new AssetRepairViewModel(api, _session);
        await root.LoadAssetsCommand.ExecuteAsync(null);
        await root.OpenAssetCommand.ExecuteAsync(root.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));
        return (root, root.Change!, api);
    }

    private static AssetListItem DesktopRow(AssetRepairViewModel root) => root.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.DesktopId);

    private static void AssertFormEmpty(ComponentChangeViewModel form)
    {
        Assert.Null(form.SelectedRemoval);
        Assert.Equal(string.Empty, form.RemovedCondition);
        Assert.Equal(string.Empty, form.InstalledCategory);
        Assert.Equal(string.Empty, form.InstalledSerial);
        Assert.Equal(string.Empty, form.Slot);
        Assert.Equal(string.Empty, form.Notes);
        Assert.Empty(form.Verification);
    }

    [Theory]
    [InlineData("removal")]
    [InlineData("condition")]
    [InlineData("category")]
    [InlineData("serial")]
    [InlineData("slot")]
    [InlineData("notes")]
    [InlineData("verification-check")]
    [InlineData("verification-result")]
    [InlineData("verification-evidence")]
    public async Task Each_kind_of_uncommitted_input_makes_the_form_dirty_and_discard_empties_it(string kind)
    {
        var (_, form, _) = await OpenCleanAsync();
        Assert.False(form.IsDirty);
        Assert.False(form.DiscardCommand.CanExecute(null));

        switch (kind)
        {
            case "removal": form.SelectedRemoval = form.InstalledComponents[0]; break;
            case "condition": form.RemovedCondition = "Worn"; break;
            case "category": form.InstalledCategory = "RAM"; break;
            case "serial": form.InstalledSerial = "SN-1"; break;
            case "slot": form.Slot = "DIMM2"; break;
            case "notes": form.Notes = "typed"; break;
            default:
                form.AddVerificationCommand.Execute(null);
                var row = form.Verification[0];
                switch (kind)
                {
                    case "verification-check": row.Check = "Boots"; break;
                    case "verification-result": row.Result = VerificationResult.Passed; break;
                    default: row.Evidence = "Seen"; break;
                }

                break;
        }

        Assert.True(form.IsDirty);
        Assert.True(form.DiscardCommand.CanExecute(null));

        form.DiscardCommand.Execute(null);

        Assert.False(form.IsDirty);
        Assert.False(form.DiscardCommand.CanExecute(null));
        AssertFormEmpty(form);
    }

    [Fact]
    public async Task Whitespace_a_blank_verification_row_and_an_automatic_slot_are_not_input()
    {
        var (_, form, _) = await OpenCleanAsync();
        form.Notes = "   ";
        form.RemovedCondition = " ";
        form.AddVerificationCommand.Execute(null);
        Assert.False(form.IsDirty);

        form.SelectedRemoval = form.InstalledComponents.Single(c => c.Category == "SSD"); // fills the slot by itself
        Assert.True(form.IsDirty);
        form.ClearRemovalCommand.Execute(null);

        Assert.Equal("M.2-1", form.Slot); // still filled in, but the user typed none of it
        Assert.False(form.IsDirty);
    }

    [Fact]
    public async Task Dirty_form_blocks_opening_another_asset_and_keeps_every_input()
    {
        var api = new RecordingAssetApi(_demo);
        var (root, form) = await OpenReplacementAsync(api);
        form.Notes = "Swapped at the bench.";
        var reads = api.Reads;

        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));

        Assert.Equal(reads, api.Reads); // refused before any request
        Assert.Same(form, root.Change);
        Assert.Equal(DemoAssetRepairApi.LaptopId, root.Asset!.Id);
        Assert.False(root.IsLoading);
        Assert.Equal(AssetRepairMessages.SaveOrDiscardFirst, root.ErrorMessage);
        Assert.Contains("Save or discard the open component change first", root.ErrorMessage);
        Assert.Equal(AssetRepairMessages.SaveOrDiscardFirst, form.SwitchBlockedNotice);
        Assert.NotNull(form.SelectedRemoval);
        Assert.Equal("Fails SMART self-test", form.RemovedCondition);
        Assert.Equal("SSD", form.InstalledCategory);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
        Assert.Equal("M.2-1", form.Slot);
        Assert.Equal("Swapped at the bench.", form.Notes);
    }

    [Fact]
    public async Task Failed_lookup_never_clears_a_dirty_form_because_it_is_refused_before_any_request()
    {
        var (root, form, api) = await OpenCleanAsync();
        form.Notes = "typed";
        _demo.NextError = new ApiError(ApiErrorKind.NotFound, Code: "not_found");
        root.ServiceTagQuery = DemoAssetRepairApi.HiddenTag; // a lookup that could only fail
        var reads = api.Reads;

        await root.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(reads, api.Reads);
        Assert.NotNull(_demo.NextError); // the injected failure was never consumed: nothing was requested
        Assert.Same(form, root.Change);
        Assert.Equal("typed", form.Notes);
        Assert.Equal(DemoAssetRepairApi.LaptopId, root.Asset!.Id);
        Assert.Equal(AssetRepairMessages.SaveOrDiscardFirst, root.ErrorMessage);
        Assert.DoesNotContain(DemoAssetRepairApi.HiddenTag, root.ErrorMessage);
    }

    [Fact]
    public async Task Tag_lookup_of_an_existing_asset_is_refused_while_dirty_too()
    {
        var (root, form, _) = await OpenCleanAsync();
        form.InstalledCategory = "RAM";
        root.ServiceTagQuery = DemoAssetRepairApi.DesktopTag;

        await root.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(DemoAssetRepairApi.LaptopId, root.Asset!.Id);
        Assert.Same(form, root.Change);
        Assert.Equal("RAM", form.InstalledCategory);
        Assert.Equal(DemoAssetRepairApi.DesktopTag, root.ServiceTagQuery); // a typed tag may stay in the box
    }

    [Fact]
    public async Task Qr_lookup_is_refused_while_dirty_and_the_scanned_token_is_still_cleared_from_the_box()
    {
        var (root, form, api) = await OpenCleanAsync();
        form.Notes = "typed";
        root.ServiceTagQuery = DemoAssetRepairApi.LaptopQrToken;
        var reads = api.Reads;

        await root.LookUpCommand.ExecuteAsync(null);

        Assert.Equal(reads, api.Reads);
        Assert.Equal(string.Empty, root.ServiceTagQuery);
        Assert.DoesNotContain(DemoAssetRepairApi.LaptopQrToken, root.ErrorMessage);
        Assert.Same(form, root.Change);
        Assert.Equal("typed", form.Notes);
    }

    [Fact]
    public async Task Discard_empties_the_form_removes_the_message_and_then_another_asset_opens()
    {
        var (root, form) = await OpenReplacementAsync();
        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));
        Assert.Equal(AssetRepairMessages.SaveOrDiscardFirst, root.ErrorMessage);

        form.DiscardCommand.Execute(null);

        Assert.False(form.IsDirty);
        Assert.Null(form.SwitchBlockedNotice);
        Assert.Null(root.ErrorMessage); // the message does not outlive its reason
        AssertFormEmpty(form);
        Assert.Equal(DemoAssetRepairApi.LaptopId, root.Asset!.Id); // discarding does not navigate by itself

        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));

        Assert.Equal(DemoAssetRepairApi.DesktopId, root.Asset!.Id);
        Assert.Equal(DemoAssetRepairApi.DesktopId, root.Change!.Asset.Id);
        Assert.Null(root.ErrorMessage);
    }

    [Fact]
    public async Task Discard_also_clears_a_conflict_and_an_error_but_keeps_the_open_asset()
    {
        var (root, form) = await OpenReplacementAsync();
        _demo.BumpVersion(DemoAssetRepairApi.LaptopId);
        await form.SubmitCommand.ExecuteAsync(null);
        Assert.True(form.HasConflict);

        form.DiscardCommand.Execute(null);

        Assert.False(form.HasConflict);
        Assert.Null(form.ErrorMessage);
        Assert.Equal(DemoAssetRepairApi.LaptopId, root.Asset!.Id);
    }

    [Fact]
    public async Task Successful_commit_clears_dirty_and_releases_the_switch()
    {
        var (root, form) = await OpenReplacementAsync();
        Assert.True(form.IsDirty);

        await form.SubmitCommand.ExecuteAsync(null);

        Assert.False(form.IsDirty);
        Assert.Null(form.ErrorMessage);
        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));
        Assert.Equal(DemoAssetRepairApi.DesktopId, root.Asset!.Id);
        Assert.Null(root.ErrorMessage);
    }

    [Fact]
    public async Task Failed_commit_keeps_the_form_dirty_and_the_switch_blocked()
    {
        var (root, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await form.SubmitCommand.ExecuteAsync(null);

        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));

        Assert.True(form.IsDirty);
        Assert.Same(form, root.Change);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
        Assert.Equal(AssetRepairMessages.SaveOrDiscardFirst, root.ErrorMessage);
    }

    [Fact]
    public async Task Switch_is_refused_while_a_commit_is_in_flight_and_discard_is_not_offered()
    {
        var (root, form) = await OpenReplacementAsync();
        var release = new TaskCompletionSource();
        _demo.Gate = release.Task;
        var write = form.SubmitCommand.ExecuteAsync(null);
        Assert.True(form.IsBusy);
        Assert.False(form.DiscardCommand.CanExecute(null));

        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));
        release.SetResult();
        await write;

        Assert.Equal(DemoAssetRepairApi.LaptopId, root.Asset!.Id);
        Assert.Equal(1, _demo.WriteCount);
        Assert.False(form.IsDirty);
        Assert.Contains(root.Components, c => c.SerialNumber == DemoAssetRepairApi.SpareSsdSerial);
    }

    [Fact]
    public async Task A_read_only_form_can_still_be_discarded_so_the_user_is_never_stuck()
    {
        var (root, form) = await OpenReplacementAsync();
        _demo.NextError = new ApiError(ApiErrorKind.Forbidden, Code: "technician_required");
        await form.SubmitCommand.ExecuteAsync(null);
        Assert.True(form.IsReadOnly);
        Assert.True(form.IsDirty);
        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));
        Assert.Equal(DemoAssetRepairApi.LaptopId, root.Asset!.Id);

        Assert.True(form.DiscardCommand.CanExecute(null));
        form.DiscardCommand.Execute(null);
        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));

        Assert.Equal(DemoAssetRepairApi.DesktopId, root.Asset!.Id);
        Assert.False(root.IsReadOnly);
        Assert.False(root.Change!.IsReadOnly);
    }

    [Fact]
    public async Task Refresh_is_still_allowed_while_dirty_and_keeps_the_input()
    {
        var (root, form) = await OpenReplacementAsync();
        _demo.BumpVersion(DemoAssetRepairApi.LaptopId);

        await root.RefreshAssetCommand.ExecuteAsync(null);

        Assert.Null(root.ErrorMessage);
        Assert.Same(form, root.Change);
        Assert.Equal("\"2\"", form.Asset.ETag);
        Assert.Equal(DemoAssetRepairApi.SpareSsdSerial, form.InstalledSerial);
    }

    [Theory]
    [InlineData(ApiErrorKind.Forbidden)]
    [InlineData(ApiErrorKind.Unauthorized)]
    public async Task Reset_during_an_in_flight_commit_ignores_the_late_answer_on_the_next_screen(ApiErrorKind kind)
    {
        var (root, form) = await OpenReplacementAsync();
        var release = new TaskCompletionSource();
        _demo.Gate = release.Task;
        var write = form.SubmitCommand.ExecuteAsync(null);

        ((IModuleReset)root).Reset(); // sign-out, another user signs in on the same screen
        await root.LoadAssetsCommand.ExecuteAsync(null);
        await root.OpenAssetCommand.ExecuteAsync(DesktopRow(root));
        var next = root.Change!;
        _demo.NextError = new ApiError(kind);
        release.SetResult();
        await write;

        Assert.False(_session.IsExpired);
        Assert.False(root.IsReadOnly);
        Assert.Null(root.ReadOnlyReason);
        Assert.Null(root.ErrorMessage);
        Assert.Same(next, root.Change);
        Assert.False(next.IsReadOnly);
        Assert.Null(next.ErrorMessage);
        Assert.Equal(DemoAssetRepairApi.DesktopId, root.Asset!.Id);
    }

    [Fact]
    public async Task Reset_also_drops_the_busy_state_and_clears_a_dirty_form()
    {
        var (root, form) = await OpenReplacementAsync();
        var release = new TaskCompletionSource();
        _demo.ReadGate = release.Task;
        var load = root.RefreshAssetCommand.ExecuteAsync(null);
        Assert.True(root.IsLoading);

        ((IModuleReset)root).Reset();

        Assert.True(form.IsDirty); // the orphaned form is not touched, it is simply no longer reachable
        Assert.Null(root.Change);
        Assert.False(root.IsLoading);
        Assert.False(root.IsListLoading);
        Assert.False(root.CancelLoadCommand.CanExecute(null));
        release.SetResult();
        await load;
        Assert.False(root.HasAsset);
        Assert.Null(root.ErrorMessage);
    }

    [Fact]
    public async Task Verification_rows_are_numbered_in_order_and_renumbered_after_a_removal()
    {
        var (_, form, _) = await OpenCleanAsync();

        form.AddVerificationCommand.Execute(null);
        form.AddVerificationCommand.Execute(null);
        form.AddVerificationCommand.Execute(null);
        Assert.Equal([1, 2, 3], form.Verification.Select(v => v.Number));

        form.RemoveVerificationCommand.Execute(form.Verification[0]);
        Assert.Equal([1, 2], form.Verification.Select(v => v.Number));
    }

    [Fact]
    public void Every_control_in_a_verification_row_binds_its_accessible_name_to_the_row_number()
    {
        var path = FindView("ComponentChangeView.xaml");
        var root = XDocument.Load(path).Root!;
        var template = root.Descendants().Single(e => e.Name.LocalName == "DataTemplate");
        var named = template.Descendants().Where(e => e.Attributes().Any(a => a.Name.LocalName == "AutomationProperties.Name")).ToList();

        Assert.Equal(4, named.Count); // check, result, evidence, remove
        Assert.All(named, e => Assert.Contains("{Binding Number", e.Attributes().Single(a => a.Name.LocalName == "AutomationProperties.Name").Value));
        var names = named.Select(e => e.Attributes().Single(a => a.Name.LocalName == "AutomationProperties.Name").Value).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    private static string FindView(string file)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "Goldtech.Desktop", "Views", "Assets", file);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Goldtech.Desktop sources not found next to the test assembly.");
    }
}
