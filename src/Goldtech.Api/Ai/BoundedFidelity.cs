using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

// Deterministic, fail-closed check for the `bounded` edit policy. It does NOT prove the rewrite means the same thing: it compares
// exact protected scalars and small English/Filipino lexicons, so a pass is never a truthfulness or diagnosis certificate.
// Inherent limits (see docs/ai/drafting-verification.md): it does not bind verbs to actors, negation to its scope, or a noun to the
// cue next to it; "did not reseat; cleaned" and "reseated; did not clean" look the same, as do swapped who-did-what clauses, causality
// without a cue word, and nouns swapped without a cue. The failure reason is for tests and operators only: it must never reach the
// model or an API response.
public static partial class BoundedFidelity
{
    public const int MaxChars = 6000;
    // New content words / output content words. Started at 0.25; the synthetic corpus references that are otherwise faithful reach 0.33
    // (they add words such as "symptom" or "technical"), so 0.35 is the smallest round value that accepts them. An injected clause is far above it.
    public const double MaxNovelty = 0.35;
    // Distinct new content words are also capped in absolute terms: 3 plus a tenth of the source's content words, so a long note
    // cannot hide a short invented clause under a low ratio.
    public const int AbsoluteNovelty = 3;
    public const double AbsoluteNoveltyShare = 0.10;
    // Share of the source's content words that the output may leave out. A rewrite that drops a third of the note has lost facts.
    public const double MaxDropped = 0.35;
    // Output length / source length. Terse notes gain articles and auxiliaries, so the upper bound has a flat allowance on top (see tests).
    public const double MinLength = 0.5, MaxLength = 1.8;
    public const int LengthSlack = 60;
    // Largest allowed move of the share of Filipino function words (0 = English, 1 = Filipino). Heuristic: a source without function words is not checked.
    public const double MaxLanguageShift = 0.5;

    [GeneratedRegex(@"\A(?:Ticket report source|Customer-product report source|Pinagmulan ng ticket report|Pinagmulan ng customer-product report):\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FramingHeader();

    public static IReadOnlySet<string> NeutralEditorialWords => BoundedLexicon.NeutralEditorial;

    public static IReadOnlyList<(string Word, string Lexicon)> FindNeutralEditorialSafetyOverlaps()
    {
        var overlaps = new List<(string Word, string Lexicon)>();
        var antonymWords = BoundedLexicon.Antonyms.SelectMany(p => p.A.Concat(p.B)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var word in BoundedLexicon.NeutralEditorial)
        {
            if (BoundedLexicon.Forbidden.Any(c => c.Pattern.IsMatch(word))) overlaps.Add((word, "Forbidden"));
            if (BoundedLexicon.Status.Any(c => c.Pattern.IsMatch(word))) overlaps.Add((word, "Status"));
            if (BoundedLexicon.ActionStates.Any(c => c.Pattern.IsMatch(word))) overlaps.Add((word, "ActionStates"));
            if (antonymWords.Contains(word)) overlaps.Add((word, "Antonyms"));
            if (BoundedLexicon.Negation.Any(c => c.Pattern.IsMatch(word))) overlaps.Add((word, "Negation"));
            if (BoundedLexicon.Uncertainty.Any(c => c.Pattern.IsMatch(word)) || BoundedLexicon.MayEnglish.IsMatch(word)) overlaps.Add((word, "Uncertainty"));
            if (BoundedLexicon.Modality.Any(c => c.Pattern.IsMatch(word))) overlaps.Add((word, "Modality"));
            if (BoundedLexicon.Attribution.IsMatch(word)) overlaps.Add((word, "Attribution"));
            if (BoundedLexicon.Quantifiers.Any(c => c.Pattern.IsMatch(word))) overlaps.Add((word, "Quantifiers"));
            if (BoundedLexicon.Role.IsMatch(word)) overlaps.Add((word, "Role"));
        }
        return overlaps;
    }

    public static bool Check(string source, string draft) => Check(source, draft, out _);

    public static bool Check(string source, string draft, out string? reason) => Check(source, draft, out reason, null, null);

    public static bool Check(string source, string draft, out string? reason, string? task, string? recordKind) => (reason = Failure(source, draft, task, recordKind)) is null;

    private static string? Failure(string source, string draft, string? task, string? recordKind)
    {
        if (string.IsNullOrWhiteSpace(draft) || draft.Length > MaxChars) return "size";
        if (!BoundedFacts.Hidden(draft).IsSubsetOf(BoundedFacts.Hidden(source))) return "characters";
        var sourceHeader = FramingHeader().Match(source);
        var isReportContext = sourceHeader.Success || string.Equals(task, "draft_report_narrative", StringComparison.Ordinal);
        var isRmaReportContext = (sourceHeader.Success && sourceHeader.Value.Contains("customer-product", StringComparison.OrdinalIgnoreCase)) ||
            (string.Equals(task, "draft_report_narrative", StringComparison.Ordinal) && string.Equals(recordKind, "product_service_case", StringComparison.Ordinal));
        if (sourceHeader.Success && !FramingHeader().IsMatch(draft))
        {
            var strippedSource = source[sourceHeader.Length..];
            if (!string.IsNullOrWhiteSpace(strippedSource)) source = strippedSource;
        }
        if (draft.Length < source.Length * MinLength || draft.Length > source.Length * MaxLength + LengthSlack) return "length";
        var s = BoundedFacts.Of(source);
        var d = BoundedFacts.Of(draft);
        if (!LockedPreserved(s.Locked, d.Locked)) return "locked_tokens";
        if (!Same(s.Quantities, d.Quantities) || !Same(s.Signed_, d.Signed_) || !Same(s.NumberWords, d.NumberWords) || !Same(s.Units, d.Units)) return "quantities";
        if (!s.Symbols_.SequenceEqual(d.Symbols_)) return "symbols";
        // With two or more identifiers or quantities the pairing of value to place matters, so their order must hold too.
        if ((s.Quantities.Count >= 2 || s.Locked.Count(BoundedFacts.IsIdentifier) >= 2) && !s.Quantities.Distinct().SequenceEqual(d.Quantities.Distinct())) return "quantity_order";
        if (!Same(s.Dates, d.Dates)) return "dates";
        if (!s.Locked.Where(BoundedFacts.IsIdentifier).Distinct().SequenceEqual(d.Locked.Where(BoundedFacts.IsIdentifier).Distinct()) || !s.Dates.Distinct().SequenceEqual(d.Dates.Distinct())) return "chronology";
        if (!Same(s.Bindings, d.Bindings)) return "binding";
        if (!Same(s.Negation, d.Negation)) return "negation";
        if (!Same(s.Uncertainty, d.Uncertainty)) return "uncertainty";
        if (s.Attribution > d.Attribution) return "uncertainty";
        if (d.Attribution > s.Attribution && !isReportContext && !s.Roles.Contains("customer")) return "uncertainty";
        if (!Same(s.Modality, d.Modality)) return "modality";
        if (!Same(s.Quantifiers, d.Quantifiers)) return "quantifiers";
        if (!Same(s.Status, d.Status)) return "status";
        if (d.Forbidden.Any(x => x.Value > s.Forbidden.GetValueOrDefault(x.Key))) return "forbidden_assertion";
        if (AddsAnAntonym(s, d)) return "antonym";
        if (!Same(s.ActionStates, d.ActionStates)) return "action_state";
        if (!RolesPreserved(s.Roles, d.Roles, isRmaReportContext) || !ProperNamesKept(s, d)) return "actors";
        if (!LanguageKept(s, d)) return "language";
        var known = s.Content.ToHashSet();
        var added = d.NoveltyContent.Where(w => !known.Contains(w)).ToList();
        if (d.NoveltyContent.Count > 0 && (double)added.Count / d.NoveltyContent.Count > MaxNovelty) return "novelty";
        if (added.Distinct().Count() > AbsoluteNovelty + (int)(s.Content.Count * AbsoluteNoveltyShare)) return "novelty";
        var kept = d.Content.ToHashSet();
        if (s.Content.Count > 0 && (double)s.Content.Count(w => !kept.Contains(w)) / s.Content.Count > MaxDropped) return "dropped_content";
        return null;
    }

    private static bool LockedPreserved(List<string> sourceLocked, List<string> draftLocked)
    {
        if (Same(sourceLocked, draftLocked)) return true;
        var derived = BoundedFacts.DerivedAcronyms(sourceLocked);
        if (derived.Count == 0) return false;
        var sCounts = sourceLocked.GroupBy(x => x, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var dCounts = draftLocked.GroupBy(x => x, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        foreach (var (token, count) in sCounts)
        {
            var dCount = dCounts.GetValueOrDefault(token);
            if (derived.Contains(token) ? dCount < count : dCount != count) return false;
        }
        foreach (var token in dCounts.Keys)
            if (!sCounts.ContainsKey(token) && !derived.Contains(token)) return false;
        return true;
    }

    private static bool Same(IEnumerable<string> a, IEnumerable<string> b) => a.Order(StringComparer.Ordinal).SequenceEqual(b.Order(StringComparer.Ordinal));

    // Customer-product report framing implies an existing customer-report narrative, so leading "Customer reported..." attribution is allowed.
    private static bool RolesPreserved(List<string> sourceRoles, List<string> draftRoles, bool isRmaReportHeader) =>
        sourceRoles.SequenceEqual(draftRoles) ||
        (isRmaReportHeader && !sourceRoles.Contains("customer") && draftRoles.Count == sourceRoles.Count + 1 && draftRoles[0] == "customer" && sourceRoles.SequenceEqual(draftRoles.Skip(1)));

    // A word the source does not use, whose opposite the source does (a swap) or, for pairs that are not everyday prepositions, whatever the source says.
    private static bool AddsAnAntonym(BoundedFacts s, BoundedFacts d)
    {
        foreach (var (a, b, common) in BoundedLexicon.Antonyms)
            foreach (var (side, other) in new[] { (a, b), (b, a) })
                if (side.Any(w => d.WordSet.Contains(w) && !s.WordSet.Contains(w)) && (!common || other.Any(s.WordSet.Contains))) return true;
        return false;
    }

    // Heuristic: a name written mid-sentence must survive and no new one may appear. Sentence-initial capitals are ignored.
    private static bool ProperNamesKept(BoundedFacts s, BoundedFacts d) =>
        s.Proper.GroupBy(x => x).All(g => d.AllWords.Count(w => w == g.Key) >= g.Count()) && d.Proper.All(s.AllWords.Contains);

    // Heuristic: compares the share of Filipino function words. A source with no function words gives no signal and is not checked.
    private static bool LanguageKept(BoundedFacts s, BoundedFacts d) => s.FilipinoShare is not { } a || d.FilipinoShare is not { } b || Math.Abs(a - b) <= MaxLanguageShift;
}
