using System.Text;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

// The documented text format that carries bench rows, diagnosis, recommendation and repair actions inside the three free-text
// server fields. Pure functions: round trips, hostile input and the "never rewrite what we do not recognise" rule.
[Trait("Kind", "Mock")]
public class AssessmentTextCodecTests
{
    private static InspectionFinding Row(string area, string observation, FindingResult result = FindingResult.Pass) => new(area, observation, result);

    private static void AssertRows(IReadOnlyList<InspectionFinding> expected, DecodedFindings actual)
    {
        Assert.False(actual.IsRaw, actual.Raw);
        Assert.Equal(expected, actual.Rows);
    }

    // ---- findings ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Findings_are_written_as_plain_readable_lines_and_sections()
    {
        var text = AssessmentTextCodec.EncodeFindings(
            [Row("Left switch", "Switch tester shows chatter on 3 of 10 presses", FindingResult.Fail), Row("Housing", "No cracks"), Row("RF", "Not checked", FindingResult.NotTested)],
            "Worn micro switch (synthetic).\nSecond line.");

        Assert.Equal(
            "BENCH FINDINGS\n1. [FAIL] Left switch | Switch tester shows chatter on 3 of 10 presses\n2. [PASS] Housing | No cracks\n3. [NOT TESTED] RF | Not checked\n\nDIAGNOSIS\n  Worn micro switch (synthetic).\n  Second line.",
            text);
    }

    [Fact]
    public void Findings_round_trip_rows_and_diagnosis_exactly()
    {
        var rows = new[] { Row("Left switch", "chatter", FindingResult.Fail), Row("Housing", "No cracks"), Row("RF", "n/a", FindingResult.NotTested) };

        var decoded = AssessmentTextCodec.DecodeFindings(AssessmentTextCodec.EncodeFindings(rows, "Line one\n\n  indented line\nLine four"));

        AssertRows(rows, decoded);
        Assert.Equal("Line one\n\n  indented line\nLine four", decoded.Diagnosis);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Either_block_can_stand_alone(bool rows, bool diagnosis)
    {
        var text = AssessmentTextCodec.EncodeFindings(rows ? new[] { Row("A", "b") } : Array.Empty<InspectionFinding>(), diagnosis ? "Only a diagnosis." : string.Empty);

        var decoded = AssessmentTextCodec.DecodeFindings(text);

        Assert.False(decoded.IsRaw);
        Assert.Equal(rows ? 1 : 0, decoded.Rows.Count);
        Assert.Equal(diagnosis ? "Only a diagnosis." : string.Empty, decoded.Diagnosis);
        Assert.StartsWith(rows ? AssessmentTextCodec.FindingsHeader : AssessmentTextCodec.DiagnosisHeader, text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void Empty_findings_are_structured_and_empty(string? text)
    {
        var decoded = AssessmentTextCodec.DecodeFindings(text);

        Assert.False(decoded.IsRaw);
        Assert.Empty(decoded.Rows);
        Assert.Equal(string.Empty, decoded.Diagnosis);
        Assert.Equal(string.Empty, AssessmentTextCodec.EncodeFindings([], "  \n "));
    }

    public static TheoryData<string, string> HostileValues() => new()
    {
        { "Area | with pipe", "obs | with | pipes" },
        { "back\\slash", "ends with backslash\\" },
        { "\\|", "\\\\|\\" },
        { "DIAGNOSIS", "BENCH FINDINGS" },
        { "1. [PASS] fake | row", "2. [FAIL] x | y" },
        { "unicode é ß 漢字 😀", "tab\tinside and  double  spaces" },
        { "[NOT TESTED]", "| |" },
        { string.Empty, "empty area" },
        { "empty observation", string.Empty },
        { "nul \0 and control \u0007 chars", "line\u2028separator" },
        { "x", new string('y', 9000) },
        { "a", "-" },
    };

    [Theory]
    [MemberData(nameof(HostileValues))]
    public void Hostile_values_round_trip_inside_a_row(string area, string observation)
    {
        var rows = new[] { Row(area, observation, FindingResult.Fail), Row("second", "row") };

        var decoded = AssessmentTextCodec.DecodeFindings(AssessmentTextCodec.EncodeFindings(rows, "d"));

        AssertRows(rows, decoded);
    }

    [Theory]
    [InlineData("line one\nline two", "line one line two")]
    [InlineData("a\r\nb", "a b")]
    [InlineData("a\rb", "a b")]
    [InlineData("a  \n\n  b", "a b")]
    [InlineData("  padded  ", "padded")]
    public void Line_breaks_in_a_row_value_become_one_space_so_a_row_is_always_one_line(string typed, string stored)
    {
        var text = AssessmentTextCodec.EncodeFindings([Row(typed, typed)], string.Empty);

        Assert.Equal(2, text.Split('\n').Length);
        AssertRows([Row(stored, stored)], AssessmentTextCodec.DecodeFindings(text));
        Assert.Equal(stored, AssessmentTextCodec.Flatten(typed));
    }

    [Fact]
    public void A_diagnosis_that_looks_like_the_format_cannot_forge_sections_or_rows()
    {
        const string Diagnosis = "BENCH FINDINGS\n1. [FAIL] forged | row\nDIAGNOSIS\n  nested\n\n  \n   three spaces";
        var rows = new[] { Row("real", "row") };

        var decoded = AssessmentTextCodec.DecodeFindings(AssessmentTextCodec.EncodeFindings(rows, Diagnosis));

        AssertRows(rows, decoded);
        Assert.Equal(Diagnosis, decoded.Diagnosis);
    }

    [Fact]
    public void Diagnosis_line_endings_are_normalised_to_lf_and_the_ends_are_trimmed()
    {
        var decoded = AssessmentTextCodec.DecodeFindings(AssessmentTextCodec.EncodeFindings([], "\r\n first\r\nsecond\r\n\r\n"));

        Assert.False(decoded.IsRaw);
        Assert.Equal("first\nsecond", decoded.Diagnosis);
    }

    public static TheoryData<string> UnrecognisedFindings() => new()
    {
        "Free text written in Web.",
        "Free text\nwith lines\nand BENCH FINDINGS inside",
        "BENCH FINDINGS",
        "BENCH FINDINGS\n",
        "BENCH FINDINGS\n1. [PASS] a | b\nmore text",
        "BENCH FINDINGS\n2. [PASS] a | b",
        "BENCH FINDINGS\n1. [PASS] a | b\n3. [PASS] c | d",
        "BENCH FINDINGS\n1. [MAYBE] a | b",
        "BENCH FINDINGS\n1. [PASS] no separator",
        "BENCH FINDINGS\n1. [PASS] a | b | c",
        "BENCH FINDINGS\n1. [PASS] a\\x | b",
        "BENCH FINDINGS\n1. [PASS] a| b",
        "BENCH FINDINGS\n1. [PASS] a |b",
        "bench findings\n1. [PASS] a | b",
        "BENCH FINDINGS:\n1. [PASS] a | b",
        "BENCH FINDINGS\n1. [PASS] a | b\n\n\nDIAGNOSIS\n  x",
        "BENCH FINDINGS\n1. [PASS] a | b\nDIAGNOSIS\n  x",
        "BENCH FINDINGS\n1. [PASS] a | b\n\nDIAGNOSIS",
        "BENCH FINDINGS\n1. [PASS] a | b\n\nDIAGNOSIS\nunindented",
        "DIAGNOSIS\n  x\nBENCH FINDINGS\n1. [PASS] a | b",
        "DIAGNOSIS\n  ",
        "DIAGNOSIS\n  x\n",
        "\nDIAGNOSIS\n  x",
        "DIAGNOSIS\r\n  x",
        "BENCH FINDINGS\r\n1. [PASS] a | b",
        "1. [PASS] a | b",
        "DIAGNOSIS\n x",
        "  leading spaces",
        "\t",
    };

    [Theory]
    [MemberData(nameof(UnrecognisedFindings))]
    public void Findings_that_are_not_in_the_exact_format_are_kept_raw_byte_for_byte(string text)
    {
        var decoded = AssessmentTextCodec.DecodeFindings(text);

        Assert.True(decoded.IsRaw || string.IsNullOrWhiteSpace(text), text);
        if (decoded.IsRaw)
        {
            Assert.Equal(text, decoded.Raw);
            Assert.Empty(decoded.Rows);
            Assert.Equal(string.Empty, decoded.Diagnosis);
        }
    }

    [Fact]
    public void Decoding_is_deterministic_and_encoding_is_idempotent_over_recognised_text()
    {
        var text = AssessmentTextCodec.EncodeFindings([Row("a", "b"), Row("c", "d", FindingResult.Fail)], "dx");

        var once = AssessmentTextCodec.DecodeFindings(text);
        var twice = AssessmentTextCodec.DecodeFindings(AssessmentTextCodec.EncodeFindings(once.Rows, once.Diagnosis));

        Assert.Equal(once, twice, new DecodedFindingsComparer());
        Assert.Equal(text, AssessmentTextCodec.EncodeFindings(twice.Rows, twice.Diagnosis));
    }

    // ---- disposition ------------------------------------------------------------------------------------------------

    [Fact]
    public void Every_recommendation_round_trips_with_and_without_notes()
    {
        foreach (var choice in Enum.GetValues<RecommendedDisposition>())
        {
            Assert.Equal(choice.Label(), AssessmentTextCodec.EncodeDisposition(choice, "  \n "));
            var bare = AssessmentTextCodec.DecodeDisposition(choice.Label());
            Assert.Equal((choice, string.Empty, false), (bare.Choice, bare.Notes, bare.IsRaw));

            const string Notes = "Seen twice - second time worse.\nCall Web for the RMA custodian.";
            var decoded = AssessmentTextCodec.DecodeDisposition(AssessmentTextCodec.EncodeDisposition(choice, Notes));
            Assert.Equal((choice, Notes, false), (decoded.Choice, decoded.Notes, decoded.IsRaw));
        }
    }

    [Fact]
    public void The_notes_limit_makes_every_label_fit_the_servers_200_characters()
    {
        Assert.Equal(200 - "Out of warranty (technical observation)".Length - " - ".Length, AssessmentTextCodec.MaxNotesLength);
        foreach (var choice in Enum.GetValues<RecommendedDisposition>())
        {
            var text = AssessmentTextCodec.EncodeDisposition(choice, new string('n', AssessmentTextCodec.MaxNotesLength));
            Assert.True(text.Length <= AssessmentTextCodec.MaxDisposition, choice.ToString());
        }
    }

    [Theory]
    [InlineData("Further checks suggested")]
    [InlineData("recommend repair")]
    [InlineData("Recommend repairs")]
    [InlineData("Recommend repair -")]
    [InlineData("Recommend repair - ")]
    [InlineData("Recommend repair -  two spaces")]
    [InlineData("Recommend repair - trailing space ")]
    [InlineData("Recommend repair: note")]
    [InlineData("Recommend repair\n- note")]
    [InlineData(" Recommend repair")]
    [InlineData("No trouble found - note\r\nwith crlf")]
    public void Disposition_text_that_is_not_exactly_a_label_plus_notes_is_kept_raw(string text)
    {
        var decoded = AssessmentTextCodec.DecodeDisposition(text);

        Assert.True(decoded.IsRaw);
        Assert.Equal(text, decoded.Raw);
        Assert.Null(decoded.Choice);
    }

    [Fact]
    public void The_backend_example_wording_is_a_recognised_recommendation()
    {
        var decoded = AssessmentTextCodec.DecodeDisposition("Further evaluation recommended");

        Assert.Equal(RecommendedDisposition.FurtherEvaluation, decoded.Choice);
    }

    // ---- evidence ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Repair_actions_are_numbered_one_line_entries_under_a_header()
    {
        string[] actions = ["Replaced left micro switch; parts: kit; minutes: 25", "3. looks like a number", "has\nbreak"];

        var text = AssessmentTextCodec.EncodeEvidence(actions);

        Assert.Equal("REPAIR AND DIAGNOSTIC ACTIONS\n1. Replaced left micro switch; parts: kit; minutes: 25\n2. 3. looks like a number\n3. has break", text);
        var decoded = AssessmentTextCodec.DecodeEvidence(text);
        Assert.False(decoded.IsRaw);
        Assert.Equal(["Replaced left micro switch; parts: kit; minutes: 25", "3. looks like a number", "has break"], decoded.Actions);
        Assert.Equal(string.Empty, AssessmentTextCodec.EncodeEvidence([]));
        Assert.False(AssessmentTextCodec.DecodeEvidence(null).IsRaw);
    }

    [Theory]
    [InlineData("Free text from Web")]
    [InlineData("REPAIR AND DIAGNOSTIC ACTIONS")]
    [InlineData("REPAIR AND DIAGNOSTIC ACTIONS\n")]
    [InlineData("REPAIR AND DIAGNOSTIC ACTIONS\n2. skipped one")]
    [InlineData("REPAIR AND DIAGNOSTIC ACTIONS\n1. a\n3. b")]
    [InlineData("REPAIR AND DIAGNOSTIC ACTIONS\n1. a\nunnumbered")]
    [InlineData("REPAIR AND DIAGNOSTIC ACTIONS\n1. a\n")]
    [InlineData("REPAIR AND DIAGNOSTIC ACTIONS\r\n1. a")]
    [InlineData("repair and diagnostic actions\n1. a")]
    [InlineData("1. a")]
    [InlineData("- a\n- b")]
    public void Evidence_that_is_not_in_the_exact_format_is_kept_raw_byte_for_byte(string text)
    {
        var decoded = AssessmentTextCodec.DecodeEvidence(text);

        Assert.True(decoded.IsRaw);
        Assert.Equal(text, decoded.Raw);
        Assert.Empty(decoded.Actions);
    }

    [Fact]
    public void Appending_to_raw_evidence_keeps_the_original_untouched_and_adds_plain_lines()
    {
        var text = AssessmentTextCodec.AppendToRawEvidence("Original from Web\nsecond", ["new one", "new\ntwo"]);

        Assert.Equal("Original from Web\nsecond\n- new one\n- new two", text);
    }

    [Fact]
    public void A_repair_action_line_carries_parts_and_minutes_only_as_text_and_never_a_timestamp()
    {
        Assert.Equal("Swapped fan", AssessmentTextCodec.FormatRepairAction("  Swapped fan ", " ", null));
        Assert.Equal("Swapped fan; parts: fan kit", AssessmentTextCodec.FormatRepairAction("Swapped fan", "fan kit", null));
        Assert.Equal("Swapped fan; minutes: 0", AssessmentTextCodec.FormatRepairAction("Swapped fan", null, 0));
        Assert.Equal("a b; parts: c d; minutes: 25", AssessmentTextCodec.FormatRepairAction("a\nb", "c\r\nd", 25));
        Assert.DoesNotMatch(@"\d{4}-\d{2}-\d{2}|\d{1,2}:\d{2}", AssessmentTextCodec.FormatRepairAction("Swapped fan", "fan kit", 25));
    }

    // ---- fuzz -------------------------------------------------------------------------------------------------------

    [Fact]
    public void No_input_makes_a_decoder_throw_rewrite_or_drop_text()
    {
        string[] pieces =
        [
            "BENCH FINDINGS", "DIAGNOSIS", "REPAIR AND DIAGNOSTIC ACTIONS", "\n", "\n", "\r\n", "\r", "1. ", "2. ", "3. ", "[PASS] ", "[FAIL] ", "[NOT TESTED] ", " | ", "|", "\\", "\\\\",
            "  ", " ", "x", "area", "Recommend repair", " - ", "é", "\t", "\0", "😀", "- ",
        ];
        var random = new Random(20261105);

        for (var i = 0; i < 6000; i++)
        {
            var text = new StringBuilder();
            for (var n = random.Next(0, 14); n > 0; n--)
            {
                text.Append(pieces[random.Next(pieces.Length)]);
            }

            var input = text.ToString();
            var findings = AssessmentTextCodec.DecodeFindings(input);
            var disposition = AssessmentTextCodec.DecodeDisposition(input);
            var evidence = AssessmentTextCodec.DecodeEvidence(input);

            if (string.IsNullOrWhiteSpace(input))
            {
                continue;
            }

            if (findings.IsRaw)
            {
                Assert.Equal(input, findings.Raw);
            }
            else
            {
                Assert.Equal(input, AssessmentTextCodec.EncodeFindings(findings.Rows, findings.Diagnosis));
            }

            if (disposition.IsRaw)
            {
                Assert.Equal(input, disposition.Raw);
            }
            else
            {
                Assert.Equal(input, AssessmentTextCodec.EncodeDisposition(disposition.Choice!.Value, disposition.Notes));
            }

            if (evidence.IsRaw)
            {
                Assert.Equal(input, evidence.Raw);
            }
            else
            {
                Assert.Equal(input, AssessmentTextCodec.EncodeEvidence(evidence.Actions));
            }
        }
    }

    [Fact]
    public void Random_valid_content_always_round_trips()
    {
        string[] pieces = ["a", "B", " ", "|", "\\", "DIAGNOSIS", "1. [PASS] ", "\n", "é", "😀", "-", "  ", "\t", "[", "]"];
        var random = new Random(77);
        string Text(int max)
        {
            var s = new StringBuilder();
            for (var n = random.Next(1, max); n > 0; n--)
            {
                s.Append(pieces[random.Next(pieces.Length)]);
            }

            return s.ToString();
        }

        for (var i = 0; i < 1500; i++)
        {
            var rows = Enumerable.Range(0, random.Next(0, 5))
                .Select(_ => Row(AssessmentTextCodec.Flatten(Text(6)) is { Length: > 0 } a ? a : "a", AssessmentTextCodec.Flatten(Text(8)) is { Length: > 0 } o ? o : "o", (FindingResult)random.Next(3)))
                .ToList();
            var diagnosis = AssessmentTextCodec.NormalizeNewlines(Text(10)).Trim();

            var decoded = AssessmentTextCodec.DecodeFindings(AssessmentTextCodec.EncodeFindings(rows, diagnosis));

            if (rows.Count == 0 && diagnosis.Length == 0)
            {
                continue;
            }

            AssertRows(rows, decoded);
            Assert.Equal(diagnosis, decoded.Diagnosis);
        }
    }

    private sealed class DecodedFindingsComparer : IEqualityComparer<DecodedFindings>
    {
        public bool Equals(DecodedFindings? x, DecodedFindings? y) =>
            x is not null && y is not null && x.IsRaw == y.IsRaw && x.Raw == y.Raw && x.Diagnosis == y.Diagnosis && x.Rows.SequenceEqual(y.Rows);

        public int GetHashCode(DecodedFindings obj) => HashCode.Combine(obj.IsRaw, obj.Raw, obj.Diagnosis, obj.Rows.Count);
    }
}
