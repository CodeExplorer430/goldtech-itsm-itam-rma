using Goldtech.Desktop.Core.Assets;

namespace Goldtech.Desktop.Core.Tests;

// SPEC-003 component-change form input rules (note preview and limit, completeness, hints, selection), against the DEMO adapter.
// Same class as AssetComponentChangeTests (partial) so the setup helper is shared. Not backend evidence.
public partial class AssetComponentChangeTests
{
    [Fact]
    public async Task Verification_entries_start_unrecorded_and_partial_entries_block_submission()
    {
        var (_, form) = await OpenReplacementAsync();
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
    public async Task Only_complete_technician_entered_verification_facts_reach_the_note()
    {
        var (_, form) = await OpenReplacementAsync();
        form.AddVerificationCommand.Execute(null);
        form.AddVerificationCommand.Execute(null); // left blank: not sent, not ticked
        form.Verification[0].Check = "Drive detected";
        form.Verification[0].Result = VerificationResult.Failed;
        form.Verification[0].Evidence = "Not listed on first boot";

        var preview = form.NotesPreview;

        Assert.Contains("- Drive detected: Failed; evidence: Not listed on first boot", preview);
        Assert.Equal(1, preview.Split('\n').Count(l => l.StartsWith("- ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Note_over_the_server_limit_is_blocked_with_a_visible_counter_and_sends_nothing()
    {
        var (_, form) = await OpenReplacementAsync();
        form.Notes = new string('x', 2000);

        Assert.True(form.NotesTooLong);
        Assert.Contains("/ 2000 characters", form.NotesCounter);
        Assert.StartsWith($"{form.NotesPreview.Length} /", form.NotesCounter);
        Assert.False(form.SubmitCommand.CanExecute(null));
        Assert.Contains("at most 2000", form.BlockedReason);

        await form.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(0, _demo.ComponentChangeCalls);

        form.Notes = "short";
        Assert.False(form.NotesTooLong);
        Assert.True(form.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task Nothing_to_change_or_missing_fields_block_submission_and_send_nothing()
    {
        var root = new AssetRepairViewModel(_demo, _session);
        await root.LoadAssetsCommand.ExecuteAsync(null);
        await root.OpenAssetCommand.ExecuteAsync(root.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));
        var form = root.Change!;

        Assert.Contains("Choose the part to remove", form.BlockedReason);
        form.InstalledSerial = "ONLY-A-SERIAL";
        Assert.Contains("category of the part to install", form.BlockedReason);
        form.InstalledCategory = "SSD";
        Assert.Contains("slot", form.BlockedReason);
        form.Slot = "M.2-2";
        Assert.Null(form.BlockedReason);
        form.SelectedRemoval = form.InstalledComponents[0];
        Assert.Contains("condition of the removed part", form.BlockedReason);

        form.RemovedCondition = " ";
        await form.SubmitCommand.ExecuteAsync(null);
        Assert.Equal(0, _demo.ComponentChangeCalls);
    }

    [Fact]
    public async Task Field_lengths_over_the_contract_limits_block_submission()
    {
        var (_, form) = await OpenReplacementAsync();

        form.InstalledCategory = new string('c', 101);
        Assert.Contains("limited to 100", form.BlockedReason);
        form.InstalledCategory = "SSD";
        form.InstalledSerial = new string('s', 201);
        Assert.Contains("serial to 200", form.BlockedReason);
        form.InstalledSerial = "OK";
        form.Slot = new string('l', 101);
        Assert.NotNull(form.BlockedReason);
    }

    [Fact]
    public async Task Hints_never_block_the_submission()
    {
        var (_, form) = await OpenReplacementAsync();
        form.InstalledCategory = "HDD";

        Assert.NotNull(form.CategoryHint);
        Assert.Null(form.BlockedReason);
        Assert.True(form.SubmitCommand.CanExecute(null));

        form.SelectedRemoval = null;
        form.RemovedCondition = string.Empty;
        form.Slot = "m.2-1"; // occupied by the SSD, which is not being removed
        Assert.Contains("currently holds SSD", form.SlotHint);
        Assert.Null(form.BlockedReason);
        Assert.True(form.SubmitCommand.CanExecute(null));
    }

    [Fact]
    public async Task Picking_the_part_to_remove_fills_the_slot_but_never_overwrites_a_slot_the_user_typed()
    {
        var root = new AssetRepairViewModel(_demo, _session);
        await root.LoadAssetsCommand.ExecuteAsync(null);
        await root.OpenAssetCommand.ExecuteAsync(root.Assets.Single(a => a.Asset.Id == DemoAssetRepairApi.LaptopId));
        var form = root.Change!;
        var ssd = form.InstalledComponents.Single(c => c.Category == "SSD");
        var ram = form.InstalledComponents.Single(c => c.Category == "RAM");

        form.SelectedRemoval = ssd;
        Assert.Equal("M.2-1", form.Slot);
        form.SelectedRemoval = ram; // the previous fill was automatic, so it follows the choice
        Assert.Equal("DIMM1", form.Slot);

        form.Slot = "DIMM2"; // typed by the user
        form.SelectedRemoval = ssd;
        Assert.Equal("DIMM2", form.Slot);
    }

    [Fact]
    public async Task Update_keeps_the_removal_choice_by_installation_id_and_drops_it_when_the_part_is_gone()
    {
        var (_, form) = await OpenReplacementAsync();
        var chosen = form.SelectedRemoval!;
        var fresh = form.Asset with { Version = form.Asset.Version + 1, ETag = "\"2\"" };

        form.Update(fresh, [.. form.InstalledComponents.Select(c => c with { InstalledAt = DateTimeOffset.UnixEpoch })]);
        Assert.Equal(chosen.InstallationId, form.SelectedRemoval!.InstallationId);
        Assert.Equal("\"2\"", form.Asset.ETag);

        var newer = fresh with { Version = 3, ETag = "\"3\"" };
        form.Update(newer, [.. form.InstalledComponents.Where(c => c.InstallationId != chosen.InstallationId)]);
        Assert.Null(form.SelectedRemoval);
        Assert.Contains("no longer installed", form.ErrorMessage);
        Assert.Equal("\"3\"", form.Asset.ETag);

        form.Update(fresh, form.InstalledComponents); // an older read never replaces a newer one
        Assert.Equal("\"3\"", form.Asset.ETag);
    }
}
