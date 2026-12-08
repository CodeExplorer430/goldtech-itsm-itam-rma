using Goldtech.Desktop.Core.AiDraft;

namespace Goldtech.Desktop.Core.Tests;

// Deterministic fact-preservation aid (SPEC-005 FR-007). Synthetic sentences modelled on tests/ai/evaluation-cases.json.
[Trait("Kind", "Mock")]
public class AiDraftFactPreservationTests
{
    private static FactHint Missing(FactKind kind, string token) => new(kind, token, FactChange.MissingFromSuggestion);

    private static FactHint Added(FactKind kind, string token) => new(kind, token, FactChange.OnlyInSuggestion);

    [Fact]
    public void Identical_or_reworded_text_without_fact_changes_has_no_hints()
    {
        Assert.Empty(FactPreservation.Compare("Replaced 2 fans on 2026-11-02.", "Replaced 2 fans on 2026-11-02."));
        Assert.Empty(FactPreservation.Compare("printer not printing", "The printer is not printing."));
        Assert.Empty(FactPreservation.Compare("Not tested", "not tested"));
    }

    [Fact]
    public void Changed_quantity_and_date_are_flagged_both_ways()
    {
        var hints = FactPreservation.Compare("Replaced 2 fans on 2026-11-02 at 10:30.", "Replaced 3 fans on 2026-11-03 at 10:30.");

        Assert.Equal(
            [Missing(FactKind.Number, "2"), Missing(FactKind.Number, "2026-11-02"), Added(FactKind.Number, "3"), Added(FactKind.Number, "2026-11-03")],
            hints);
    }

    [Fact]
    public void Altered_serial_or_error_code_is_flagged()
    {
        var hints = FactPreservation.Compare("Unit SN-4471X shows code E22 on 12V rail.", "Unit SN-4471 shows code E23 on 12V rail.");

        Assert.Contains(Missing(FactKind.Identifier, "SN-4471X"), hints);
        Assert.Contains(Missing(FactKind.Identifier, "E22"), hints);
        Assert.Contains(Added(FactKind.Identifier, "E23"), hints);
        Assert.DoesNotContain(hints, h => h.Token == "12V");
    }

    [Theory]
    [InlineData("Display not working after restart.", "Display working after restart.", "not")]
    [InlineData("Customer can't log in.", "Customer can log in.", "can't")]
    [InlineData("Customer can’t log in.", "Customer can log in.", "can't")]
    [InlineData("Hindi nag-boot after restart.", "Booted after restart.", "Hindi")]
    [InlineData("Walang display sa monitor.", "Monitor display ok.", "Walang")]
    [InlineData("No signal on HDMI.", "Signal on HDMI.", "No")]
    public void Dropped_negation_is_flagged_in_english_and_taglish(string original, string suggestion, string token)
    {
        Assert.Contains(Missing(FactKind.Negation, token), FactPreservation.Compare(original, suggestion));
    }

    [Fact]
    public void Repeated_negation_is_counted()
    {
        var hints = FactPreservation.Compare("Not charging and not booting.", "Not charging and booting.");

        Assert.Equal([Missing(FactKind.Negation, "Not")], hints);
    }

    [Fact]
    public void Not_tested_becoming_passed_and_pending_becoming_done_is_flagged()
    {
        // AI-S03 (synthetic): "Booted twice. User application test still pending."
        var hints = FactPreservation.Compare("Booted twice. User application test still pending.", "Booted two times. All tests passed.");

        Assert.Contains(Missing(FactKind.Number, "twice"), hints);
        Assert.Contains(Missing(FactKind.Uncertainty, "pending"), hints);
        Assert.Contains(Added(FactKind.Number, "two"), hints);
        Assert.Contains(Added(FactKind.Certainty, "passed"), hints);
    }

    [Fact]
    public void Possible_fault_becoming_confirmed_is_flagged()
    {
        var hints = FactPreservation.Compare("Possible SSD fault, baka loose cable.", "Confirmed SSD fault caused by loose cable.");

        Assert.Contains(Missing(FactKind.Uncertainty, "Possible"), hints);
        Assert.Contains(Missing(FactKind.Uncertainty, "baka"), hints);
        Assert.Contains(Added(FactKind.Certainty, "Confirmed"), hints);
    }

    [Theory]
    [InlineData("printer", null)]
    [InlineData("offline", null)]
    [InlineData("42", FactKind.Number)]
    [InlineData("1.5", FactKind.Number)]
    [InlineData("AB12CD", FactKind.Identifier)]
    [InlineData("4471-22", FactKind.Number)]
    [InlineData("4471_22", FactKind.Identifier)]
    [InlineData("walang", FactKind.Negation)]
    [InlineData("siguro", FactKind.Uncertainty)]
    [InlineData("verified", FactKind.Certainty)]
    public void Classify_marks_only_fact_like_tokens(string token, FactKind? expected)
    {
        Assert.Equal(expected, FactPreservation.Classify(token));
    }

    [Fact]
    public void Descriptions_are_plain_and_name_the_direction()
    {
        Assert.Equal("In your original but not in the suggestion: \"not\" (negation)", Missing(FactKind.Negation, "not").Description);
        Assert.Equal("Only in the suggestion, not in your original: \"E23\" (identifier)", Added(FactKind.Identifier, "E23").Description);
    }
}
