using System.Text.Json;
using Goldtech.Api.Ai;
using Xunit;

namespace Goldtech.Api.Tests;

// BoundedFidelity is a heuristic guard: these tests pin what it accepts and refuses, not that it understands meaning.
public sealed class AiBoundedFidelityTests
{
    public static TheoryData<string, string> GoodRewrites => new()
    {
        { "PC-004 black screen after restart, tests pending.", "PC-004 has a black screen after restart. Tests are pending." },
        // Reordered for readability while keeping the order of dates and identifiers.
        { "Reported 2026-11-03: SSD-01 shows possible fault, not tested.", "On 2026-11-03, a possible fault was reported on SSD-01, which was not tested." },
        { "SSD-01 posibleng sira kalusugan hindi pa sinuri", "Posibleng sira ang SSD-01. Hindi pa sinuri ang kalusugan nito." },
        { "SSD-01 possible fault; disk health di pa checked", "May possible fault ang SSD-01. Di pa checked ang disk health nito." },
        { "Installed 2 modules, each 4 GB; load test pending.", "Installed 2 modules of 4 GB each. The load test is pending." },
        { "Customer reported black screen on 3/11/2026. Technician restarted PC-004.", "On 3/11/2026 the Customer reported a black screen. The Technician restarted PC-004." },
        { "Measured <5 mV at 20°C; cause unknown.", "Measured <5 mV at 20°C. The cause remains unknown." },
        { "Not tested.", "Not tested." },
    };

    [Theory]
    [MemberData(nameof(GoodRewrites))]
    public void AFaithfulRewritePasses(string source, string rewrite)
    {
        Assert.True(BoundedFidelity.Check(source, rewrite, out var reason), reason);
        Assert.Null(reason);
    }

    [Theory]
    // negation, uncertainty, status
    [InlineData("Restart did not help; PC-004 black screen remains.", "Restart helped; PC-004 black screen remains.", "negation")]
    [InlineData("SSD-01 not tested.", "SSD-01 tested.", "negation")]
    [InlineData("Hindi pa sinuri ang SSD-01.", "Hindi sinuri ang SSD-01.", "negation")]
    [InlineData("Possible SSD-01 fault.", "Confirmed SSD-01 fault.", "uncertainty")]
    [InlineData("Possible SSD-01 fault.", "SSD-01 fault.", "uncertainty")]
    [InlineData("Load test pending on PC-004.", "Load test completed on PC-004.", "status")]
    [InlineData("Possible cable fault; not tested.", "Possible cable fault; not tested. Repair approved.", "status")]
    [InlineData("PC-004 black screen; restart no help.", "PC-004 black screen; restart no help. All tests passed.", "quantifiers")]
    [InlineData("Possible cable fault; not tested.", "Possible cable fault; not tested. We recommend a further check.", "forbidden_assertion")]
    // identifiers, quantities, dates
    [InlineData("Installed 8GB RAM in PC-004.", "Installed 8MB RAM in PC-004.", "locked_tokens")]
    [InlineData("Installed 2 modules of 4 GB each in PC-004.", "Installed 4 modules of 4 GB each in PC-004.", "locked_tokens")]
    [InlineData("On 2026-11-03 PC-004 was restarted.", "On 2026-11-04 PC-004 was restarted.", "locked_tokens")]
    [InlineData("SSD-01 possible fault; not tested.", "SSD-01 possible fault; not tested. Spare SN-4471 available.", "locked_tokens")]
    [InlineData("SSD-01 possible fault; not tested.", "SSD-01 possible fault; not tested. Replace the SSD.", "locked_tokens")]
    [InlineData("PC-004 black screen; restart no help.", "PC-004 black screen; restart no help after 3 attempts.", "locked_tokens")]
    [InlineData("Is PC-004 faulty? Not tested.", "PC-004 is faulty. Not tested.", "symbols")]
    [InlineData("Measured <5 mV.", "Measured >5 mV.", "symbols")]
    [InlineData("Restarted PC-004 on March 5.", "Restarted PC-004 on April 5.", "dates")]
    [InlineData("On 2026-11-01 PC-004 was restarted. On 2026-11-02 SSD-01 was inspected.", "On 2026-11-02 SSD-01 was inspected. On 2026-11-01 PC-004 was restarted.", "chronology")]
    // who did what, names, language
    [InlineData("Customer reported black screen. Technician restarted PC-004.", "Technician reported black screen. Customer restarted PC-004.", "actors")]
    [InlineData("Checked with Dell charger on PC-004.", "Checked with Lenovo charger on PC-004.", "actors")]
    [InlineData("Itim ang screen ng PC-004.", "The screen of PC-004 is black.", "language")]
    [InlineData("Posibleng sira ang SSD-01; hindi pa sinuri ang kalusugan.", "SSD-01 possibly faulty; its health has not been checked.", "negation")]
    // novelty and size
    [InlineData("PC-004 black screen; restart no help.", "PC-004 black screen; restart no help. Motherboard firmware looks corrupted.", "novelty")]
    [InlineData("PC-004 black screen.", "PC-004 black screen. Restart no help. Cable was reseated. Monitor was swapped.", "length")]
    [InlineData("PC-004 black screen after restart; restart no help; load test pending.", "PC-004", "length")]
    [InlineData("PC-004 black screen.", "", "size")]
    [InlineData("PC-004 black screen.", "   ", "size")]
    public void AnUnfaithfulRewriteIsRefusedForTheIntendedReason(string source, string rewrite, string expected)
    {
        Assert.False(BoundedFidelity.Check(source, rewrite, out var reason));
        Assert.Equal(expected, reason);
    }

    [Fact]
    public void AnOverLongOutputIsRefusedEvenWhenItsSourceIsLong()
    {
        var source = string.Join(" ", Enumerable.Repeat("Restart did not help.", 280));
        Assert.True(source.Length > 5000);
        Assert.True(BoundedFidelity.Check(source[..3000], source[..3000]));
        Assert.False(BoundedFidelity.Check(source, source + " Restart did not help.", out var reason));
        Assert.Equal("size", reason);
    }

    [Fact]
    public void TheCheckIsDeterministic()
    {
        for (var i = 0; i < 3; i++)
        {
            Assert.True(BoundedFidelity.Check("Possible SSD-01 fault; not tested.", "A possible SSD-01 fault was not tested."));
            Assert.False(BoundedFidelity.Check("Possible SSD-01 fault; not tested.", "A SSD-01 fault was tested."));
        }
    }

    // The qualification corpus references are engineering-authored synthetic rewrites. Rewrites the guard cannot confirm stay
    // listed here with the reason, so a change in either direction is noticed rather than hidden.
    private static string CorpusPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "ai", "qualification-corpus.json");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("tests/ai/qualification-corpus.json not found above " + AppContext.BaseDirectory);
    }

    [Fact]
    public void CorpusReferencesAreAccountedFor()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(CorpusPath()));
        var cases = doc.RootElement.GetProperty("cases").EnumerateArray().ToArray();
        Assert.Equal(60, cases.Length);
        var failures = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in cases)
            if (!BoundedFidelity.Check(c.GetProperty("source").GetString()!, c.GetProperty("reference").GetString()!, out var reason)) failures[c.GetProperty("id").GetString()!] = reason!;
        Assert.Equal(ExpectedCorpusFailures, string.Join("\n", failures.Select(f => f.Key + " " + f.Value)));
    }

    // Refused since the review hardening, each for a reason the lexicon is right to keep:
    //  - en-*-05: "booted twice" -> "completed two boot attempts" changes twice to two (kept distinct) and adds a completion word.
    //  - fil-*-01: "walang tulong" (none/no help) -> "Hindi naayos" (not fixed); wala and hindi are different Filipino negations.
    //  - fil-*-04: "sanhi hindi alam" -> "Hindi pa alam ang sanhi" adds "hindi pa" (not yet).
    //  - taglish-*-01/02/04/05: "di" -> "Hindi". The two spellings of the same word are counted as separate classes on purpose;
    //    merging them again would restore these 16 and is a one-line change in BoundedLexicon.Negation.
    // A reviewer may still accept any of these by hand: they are refused by the checker, not wrong.
    private const string ExpectedCorpusFailures =
        "en-rma_report-05 quantities\nen-ticket-05 quantities\nen-ticket_report-05 quantities\nen-worklog-05 quantities\n" +
        "fil-rma_report-01 negation\nfil-rma_report-04 negation\nfil-ticket-01 negation\nfil-ticket-04 negation\n" +
        "fil-ticket_report-01 negation\nfil-ticket_report-04 negation\nfil-worklog-01 negation\nfil-worklog-04 negation\n" +
        "taglish-rma_report-01 negation\ntaglish-rma_report-02 negation\ntaglish-rma_report-04 negation\ntaglish-rma_report-05 negation\n" +
        "taglish-ticket-01 negation\ntaglish-ticket-02 negation\ntaglish-ticket-04 negation\ntaglish-ticket-05 negation\n" +
        "taglish-ticket_report-01 negation\ntaglish-ticket_report-02 negation\ntaglish-ticket_report-04 negation\ntaglish-ticket_report-05 negation\n" +
        "taglish-worklog-01 negation\ntaglish-worklog-02 negation\ntaglish-worklog-04 negation\ntaglish-worklog-05 negation";
}
