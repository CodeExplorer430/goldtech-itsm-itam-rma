using System.Diagnostics;
using Goldtech.Api.Ai;
using Xunit;

namespace Goldtech.Api.Tests;

// Bypasses found in review of the first bounded checker. Every row must fail closed; false rejects are acceptable, false passes are not.
public sealed class AiBoundedHardeningTests
{
    private const string LongNote = "Technician restarted PC-004 after the customer reported a black screen on 2026-11-03. The fan was cleaned and the cable was reseated. Load test pending.";

    [Theory]
    // modality, future, condition
    [InlineData("Fan to be replaced.", "Fan was replaced.", "modality")]
    [InlineData("Repair to be done.", "Repair is done.", "modality")]
    [InlineData("Disk needs checking.", "Disk was checked.", "modality")]
    [InlineData("Cable should be tested.", "Cable is tested.", "modality")]
    [InlineData("Restart if the screen stays black.", "Restart the screen stays black.", "modality")]
    [InlineData("Only PC-004 was restarted.", "PC-004 was restarted.", "modality")]
    [InlineData("SSD-01 swap is planned.", "SSD-01 swap is done.", "modality")]
    // direction of a move
    [InlineData("Moved the cable from PC-004 to SSD-01.", "Moved the cable to PC-004 from SSD-01.", "binding")]
    // outcomes and states
    [InlineData("Warranty claim submitted.", "Warranty claim accepted.", "status")]
    [InlineData("Request closed.", "Request granted.", "status")]
    [InlineData("Fault verified on PC-004.", "Fault on PC-004.", "status")]
    // antonyms
    [InlineData("Fan noisy.", "Fan silent.", "antonym")]
    [InlineData("Printer works after restart.", "Printer fails after restart.", "antonym")]
    [InlineData("Fan is working.", "Fan is faulty.", "antonym")]
    [InlineData("Port open.", "Port closed.", "status")]
    [InlineData("Cable good.", "Cable bad.", "antonym")]
    [InlineData("Switch is on.", "Switch is off.", "antonym")]
    // units and numbers
    [InlineData("Link measured 100 Mbps.", "Link measured 100 Gbps.", "quantities")]
    [InlineData("Installed 8 gigabytes of RAM.", "Installed 8 megabytes of RAM.", "quantities")]
    [InlineData("Link speed in Mbps.", "Link speed in Gbps.", "quantities")]
    [InlineData("Reseated twenty cables.", "Reseated thirty cables.", "quantities")]
    [InlineData("Restarted once.", "Restarted twice.", "quantities")]
    [InlineData("Restarted two times.", "Restarted three times.", "quantities")]
    [InlineData("Restarted twice.", "Restarted three times.", "quantities")]
    [InlineData("Checked the first port.", "Checked the third port.", "quantities")]
    // causality and diagnosis without a named identifier
    [InlineData(LongNote, LongNote + " The failure is due to a clogged heatsink.", "forbidden_assertion")]
    [InlineData("Black screen on PC-004.", "Black screen on PC-004 because of dust.", "forbidden_assertion")]
    [InlineData("Black screen on PC-004.", "Black screen on PC-004. Fault identified.", "status")]
    // qualifiers and quantifiers that must not be dropped
    [InlineData("Intermittent black screen on PC-004.", "Black screen on PC-004.", "uncertainty")]
    [InlineData("Cause unknown; restart done on PC-004.", "Restart done on PC-004.", "uncertainty")]
    [InlineData("Disk partially tested on PC-004.", "Disk tested on PC-004.", "uncertainty")]
    [InlineData("Zero faults seen on PC-004.", "Faults seen on PC-004.", "uncertainty")]
    [InlineData("Perhaps a cable fault.", "A cable fault.", "uncertainty")]
    [InlineData("Yata sira ang SSD-01.", "Sira ang SSD-01.", "uncertainty")]
    [InlineData("Marahil sira ang SSD-01.", "Sira ang SSD-01.", "uncertainty")]
    [InlineData("Some ports failed.", "Ports failed.", "quantifiers")]
    [InlineData("All ports passed.", "Ports passed.", "quantifiers")]
    // pairing and order
    [InlineData("PC-004 has 8 GB, SSD-01 has 4 GB.", "PC-004 has 4 GB, SSD-01 has 8 GB.", "quantity_order")]
    [InlineData("Load <5 A; temp >40°C.", "Load >5 A; temp <40°C.", "symbols")]
    [InlineData("Load <5 A; temp >40°C.", "Load >40°C; temp <5 A.", "symbols")]
    [InlineData("Measured ≈5 V.", "Measured ≠5 V.", "symbols")]
    // Unicode
    [InlineData("Measured 5 V.", "Measured −5 V.", "quantities")]
    [InlineData("Measured <5 V.", "Measured ＞5 V.", "symbols")]
    [InlineData("PC-004 black screen.", "PC-004 black​ screen.", "characters")]
    [InlineData("PC-004 black screen.", "PC-004 black ‮screen.", "characters")]
    [InlineData("PC-004 black screen.", "PC-004 black screen.", "characters")]
    // Filipino negative-outcome class (fil-neg) stays distinct from ayaw, English neg, and affirmative outcomes
    [InlineData("Hindi gumagana ang PC-004.", "Gumagana ang PC-004.", "negation")]
    [InlineData("Wala pang sira ang PC-004.", "May sira ang PC-004.", "negation")]
    [InlineData("Ayaw mag-boot ng PC-004.", "Hindi mag-boot ng PC-004.", "negation")]
    // novelty beyond the ratio
    [InlineData("Black screen after restart. Fan cable loose. Monitor flickers. Power supply warm. Keyboard sticky on PC-004.", "Black screen after restart on PC-004. Keyboard sticky. Black screen after restart again and again.", "dropped_content")]
    public void ABypassIsRefusedForTheIntendedReason(string source, string rewrite, string expected)
    {
        Assert.False(BoundedFidelity.Check(source, rewrite, out var reason));
        Assert.Equal(expected, reason);
    }

    // Documented in docs/ai/drafting-verification.md: these pass because the checker does not bind verbs to actors or negation to its scope.
    [Fact]
    public void KnownLimit_NegationScopeSwapPasses() =>
        Assert.True(BoundedFidelity.Check("Did not reseat cable; cleaned fan.", "Reseated cable; did not clean fan."));

    [Fact]
    public void KnownLimit_VerbActorSwapPasses() =>
        Assert.True(BoundedFidelity.Check("Customer restarted PC-004, technician replaced PSU.", "Customer replaced PC-004, technician restarted PSU."));

    [Theory]
    [InlineData("PC-004 black screen after restart; restart di gumana; testing pending.", "Black screen pa rin ang PC-004. Restart di gumana; pending pa ang testing.")]
    [InlineData("Fan was cleaned and the cable reseated on PC-004.", "On PC-004 the fan was cleaned and the cable was reseated.")]
    // di, 'di and hindi are one word; twice is two times, thrice is three times.
    [InlineData("Restart di gumana; di pa checked ang SSD-01.", "Hindi gumana ang restart; hindi pa checked ang SSD-01.")]
    [InlineData("Hindi pa tapos ang PC-004; 'di pa sigurado ang sanhi.", "Di pa tapos ang PC-004; hindi pa sigurado ang sanhi.")]
    [InlineData("USB-009 booted twice; load test pending.", "USB-009 booted two times; load test is pending.")]
    [InlineData("USB-009 booted thrice; load test pending.", "USB-009 booted three times; load test is pending.")]
    [InlineData("SSD-01 possible fault; not tested; load test pending.", "Possible SSD-01 fault. It was not tested, and the load test is pending.")]
    public void FaithfulRewritesStillPass(string source, string rewrite)
    {
        Assert.True(BoundedFidelity.Check(source, rewrite, out var reason), reason);
    }

    [Fact]
    public void ALongSourceAndOutputAreCheckedQuickly()
    {
        string Note(int i) => $"Technician restarted PC-{i:000} and the fan was cleaned; SSD-{i:000} possible fault, not tested; 2026-11-{i % 28 + 1:00} load test pending. ";
        var source = string.Concat(Enumerable.Range(1, 60).Select(Note))[..4000];
        var output = source.Replace("restarted", "restarted again").Replace("fan was", "fan has been");
        Assert.InRange(output.Length, 4000, 6000);
        _ = BoundedFidelity.Check("Not tested.", "Not tested."); // warm-up: compiling the patterns is not the check
        var clock = Stopwatch.StartNew();
        var result = BoundedFidelity.Check(source, output, out var reason);
        clock.Stop();
        Assert.True(clock.ElapsedMilliseconds < 200, $"took {clock.ElapsedMilliseconds} ms");
        Assert.True(result, reason); // a faithful long rewrite passes, so every check ran on 4000+ characters within the budget
    }
}
