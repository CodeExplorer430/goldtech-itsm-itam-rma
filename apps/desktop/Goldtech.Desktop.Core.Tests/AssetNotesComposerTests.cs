using Goldtech.Desktop.Core.Assets;

namespace Goldtech.Desktop.Core.Tests;

// The labelled block that carries the removed part, its condition and the technician's verification facts inside the one
// contract field `notes` (1..2000 characters). Pure function, synthetic values.
[Trait("Kind", "Mock")]
public class AssetNotesComposerTests
{
    private static readonly InstalledComponent Ssd = new(
        new Guid("aaaaaaaa-0000-4000-8000-000000000001"), new Guid("bbbbbbbb-0000-4000-8000-000000000001"), "SSD", "SYN-SSD-1", "M.2-1", Guid.Empty, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Replacement_with_verification_and_notes_has_the_documented_fixed_format()
    {
        var text = ComponentChangeNotes.Compose(
            Ssd,
            "Fails SMART self-test",
            "SSD",
            "SYN-SSD-2",
            "M.2-1",
            [new VerificationFact("Boots to OS", VerificationResult.Passed, "Reached sign-in twice"), new VerificationFact("Drive listed", VerificationResult.Failed, "Missing at first boot")],
            "Swapped at the bench.");

        Assert.Equal(
            "Component change - technician record\n"
            + "Removed part: SSD; serial SYN-SSD-1; slot M.2-1\n"
            + "Removed part condition or reason: Fails SMART self-test\n"
            + "Installed part: SSD; serial SYN-SSD-2; slot M.2-1\n"
            + "Verification checks entered by the technician:\n"
            + "- Boots to OS: Passed; evidence: Reached sign-in twice\n"
            + "- Drive listed: Failed; evidence: Missing at first boot\n"
            + "Technician notes:\n"
            + "Swapped at the bench.",
            text);
    }

    [Fact]
    public void Install_only_without_serial_or_notes_has_no_removal_verification_or_notes_lines()
    {
        var text = ComponentChangeNotes.Compose(null, string.Empty, "Memory", "  ", "DIMM2", [], string.Empty);

        Assert.Equal("Component change - technician record\nInstalled part: Memory; serial not recorded; slot DIMM2", text);
    }

    [Fact]
    public void Removal_only_has_no_installed_line()
    {
        var text = ComponentChangeNotes.Compose(Ssd with { SerialNumber = null }, "Damaged connector", string.Empty, string.Empty, "M.2-1", [], string.Empty);

        Assert.Equal(
            "Component change - technician record\nRemoved part: SSD; serial not recorded; slot M.2-1\nRemoved part condition or reason: Damaged connector",
            text);
    }

    [Fact]
    public void Line_breaks_in_single_line_fields_cannot_forge_labelled_lines()
    {
        var text = ComponentChangeNotes.Compose(
            Ssd, "Cracked\nInstalled part: Fake; serial X; slot Y", "RAM", "S1\r\nS2", "DIMM1",
            [new VerificationFact("Check\nA", VerificationResult.Passed, "ev\nidence")], "line one\r\nline two");

        var lines = text.Split('\n');
        Assert.Single(lines, l => l.StartsWith("Installed part:", StringComparison.Ordinal));
        Assert.Contains("Removed part condition or reason: Cracked Installed part: Fake; serial X; slot Y", lines);
        Assert.Contains("Installed part: RAM; serial S1 S2; slot DIMM1", lines);
        Assert.Contains("- Check A: Passed; evidence: ev idence", lines);
        Assert.EndsWith("Technician notes:\nline one\nline two", text);
    }

    [Fact]
    public void Same_inputs_always_produce_the_same_text()
    {
        string Make() => ComponentChangeNotes.Compose(Ssd, "worn", "SSD", "S9", "M.2-1", [new VerificationFact("c", VerificationResult.Passed, "e")], "n");

        Assert.Equal(Make(), Make());
    }

    [Fact]
    public void Counter_text_states_the_server_limit()
    {
        Assert.Equal(2000, ComponentChangeNotes.MaxLength);
        Assert.Equal("12 / 2000 characters", ComponentChangeNotes.Counter(12));
    }

    [Fact]
    public void Signature_distinguishes_every_part_of_the_request()
    {
        var baseline = new ComponentChange(Ssd.InstallationId, new NewComponentPart("SSD", "S1"), "M.2-1", "n");

        Assert.Equal(baseline.Signature, (baseline with { }).Signature);
        Assert.NotEqual(baseline.Signature, (baseline with { RemovedInstallationId = null }).Signature);
        Assert.NotEqual(baseline.Signature, (baseline with { NewComponent = new NewComponentPart("SSD", "S2") }).Signature);
        Assert.NotEqual(baseline.Signature, (baseline with { Slot = "M.2-2" }).Signature);
        Assert.NotEqual(baseline.Signature, (baseline with { Notes = "m" }).Signature);
    }
}
