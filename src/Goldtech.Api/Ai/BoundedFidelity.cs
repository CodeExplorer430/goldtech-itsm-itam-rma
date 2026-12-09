using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

// Deterministic, fail-closed check for the `bounded` edit policy. It does NOT prove the rewrite means the same thing: it compares
// exact protected scalars and a small English/Filipino lexicon, so a pass is never a truthfulness or diagnosis certificate.
// The failure reason is for tests and operators only; it must never reach the model or an API response.
public static partial class BoundedFidelity
{
    public const int MaxChars = 6000;
    // New content words / output content words. Started at 0.25; the synthetic corpus references that are otherwise faithful reach 0.33
    // (they add words such as "symptom" or "technical"), so 0.35 is the smallest round value that accepts them. An injected clause is far above it.
    public const double MaxNovelty = 0.35;
    // Output length / source length. Terse notes gain articles and auxiliaries, so the upper bound has a flat allowance on top (see tests).
    public const double MinLength = 0.5, MaxLength = 1.6;
    public const int LengthSlack = 40;
    // Largest allowed move of the share of Filipino function words (0 = English, 1 = Filipino). Heuristic, see Language().
    public const double MaxLanguageShift = 0.5;

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[-./:][\p{L}\p{N}]+)*", RegexOptions.CultureInvariant)] private static partial Regex Tokens();
    [GeneratedRegex(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)(?=\p{L})", RegexOptions.CultureInvariant)] private static partial Regex DigitThenLetter();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])[-+]\d+(?:\.\d+)?", RegexOptions.CultureInvariant)] private static partial Regex Signed();
    [GeneratedRegex(@"[<>=≤≥~±?]", RegexOptions.CultureInvariant)] private static partial Regex Symbols();
    [GeneratedRegex(@"\p{L}[\p{L}']*", RegexOptions.CultureInvariant)] private static partial Regex Words();
    [GeneratedRegex(@"\p{Ll}\p{Lu}", RegexOptions.CultureInvariant)] private static partial Regex InnerCapital();

    public static bool Check(string source, string draft) => Check(source, draft, out _);

    public static bool Check(string source, string draft, out string? reason) => (reason = Failure(source, draft)) is null;

    private static string? Failure(string source, string draft)
    {
        if (string.IsNullOrWhiteSpace(draft) || draft.Length > MaxChars) return "size";
        if (draft.Length < source.Length * MinLength || draft.Length > source.Length * MaxLength + LengthSlack) return "length";
        var s = Facts.Of(source);
        var d = Facts.Of(draft);
        if (!Same(s.Locked, d.Locked)) return "locked_tokens";
        if (!Same(s.Quantities, d.Quantities) || !Same(s.Signed, d.Signed) || !Same(s.Symbols, d.Symbols) || !Same(s.NumberWords, d.NumberWords)) return "quantities";
        if (!Same(s.Dates, d.Dates)) return "dates";
        if (!s.Locked.Where(IsIdentifier).Distinct().SequenceEqual(d.Locked.Where(IsIdentifier).Distinct()) || !s.Dates.Distinct().SequenceEqual(d.Dates.Distinct())) return "chronology";
        if (!Same(s.Negation, d.Negation)) return "negation";
        if (!Same(s.Uncertainty, d.Uncertainty)) return "uncertainty";
        if (!Same(s.Status, d.Status)) return "status";
        if (d.Forbidden.Any(x => x.Value > s.Forbidden.GetValueOrDefault(x.Key))) return "forbidden_assertion";
        if (!s.Roles.SequenceEqual(d.Roles) || !ProperNamesKept(s, d)) return "actors";
        if (!LanguageKept(s, d)) return "language";
        if (Novelty(s, d) > MaxNovelty) return "novelty";
        return null;
    }

    private static bool Same(IEnumerable<string> a, IEnumerable<string> b) => a.Order(StringComparer.Ordinal).SequenceEqual(b.Order(StringComparer.Ordinal));

    // Heuristic: a name written mid-sentence must survive and no new one may appear. Sentence-initial capitals are ignored.
    private static bool ProperNamesKept(Facts s, Facts d) =>
        s.Proper.GroupBy(x => x).All(g => d.AllWords.Count(w => w == g.Key) >= g.Count()) && d.Proper.All(s.AllWords.Contains);

    // Heuristic: compares the share of Filipino function words. A source with no function words gives no signal and is not checked.
    private static bool LanguageKept(Facts s, Facts d) => s.FilipinoShare is not { } a || d.FilipinoShare is not { } b || Math.Abs(a - b) <= MaxLanguageShift;

    private static double Novelty(Facts s, Facts d)
    {
        var known = s.Content.ToHashSet();
        return d.Content.Count == 0 ? 0 : (double)d.Content.Count(w => !known.Contains(w)) / d.Content.Count;
    }

    private sealed class Facts
    {
        public List<string> Locked = [], Quantities = [], Signed = [], Symbols = [], NumberWords = [], Dates = [], Roles = [], Negation = [], Uncertainty = [], Status = [], Proper = [], AllWords = [], Content = [];
        public Dictionary<string, int> Forbidden = [];
        public double? FilipinoShare;

        public static Facts Of(string text)
        {
            var f = new Facts();
            var split = DigitThenLetter().Replace(text, "$1 ");
            f.Locked = Tokens().Matches(split).Select(m => m.Value).Where(IsLocked).ToList();
            f.Signed = Signed().Matches(split).Select(m => m.Value).ToList();
            f.Symbols = Symbols().Matches(split).Select(m => m.Value).ToList();
            f.Quantities = BoundedLexicon.SymbolUnit.Matches(split).Select(m => m.Groups[1].Value.Replace(',', '.') + " " + Regex.Replace(m.Groups[2].Value, @"\s", ""))
                .Concat(BoundedLexicon.WordUnit.Matches(split).Select(m => m.Groups[1].Value.Replace(',', '.') + " " + m.Groups[2].Value.ToLowerInvariant().TrimEnd('s'))).ToList();
            f.Dates = Dates(text);
            var norm = text.ToLowerInvariant();
            foreach (var (pattern, to) in BoundedLexicon.Canonical) norm = pattern.Replace(norm, to);
            f.NumberWords = BoundedLexicon.NumberWord.Matches(norm).Select(m => BoundedLexicon.NumberKey(m.Value)).ToList();
            var words = Words().Matches(norm).Select(m => m.Value.Replace("'", "")).ToList();
            var filipino = words.Count(BoundedLexicon.Filipino.Contains);
            var english = words.Count(BoundedLexicon.English.Contains);
            f.FilipinoShare = filipino + english == 0 ? null : (double)filipino / (filipino + english);
            f.Negation = Enumerable.Repeat("neg", BoundedLexicon.Negation.Matches(norm).Count).ToList();
            f.Negation.AddRange(Repeated(norm, BoundedLexicon.Phrases));
            f.Uncertainty = Repeated(norm, BoundedLexicon.Uncertainty);
            if (f.FilipinoShare is null or < 0.5) f.Uncertainty.AddRange(Enumerable.Repeat("may", BoundedLexicon.May.Matches(norm).Count));
            f.Status = Repeated(norm, BoundedLexicon.Status);
            f.Forbidden = BoundedLexicon.Forbidden.ToDictionary(x => x.Key, x => x.Pattern.Matches(norm).Count);
            f.Roles = BoundedLexicon.Role.Matches(norm).Select(m => m.Groups[1].Value).ToList();
            f.AllWords = words;
            f.Content = words.Where(w => w.Length >= 3 && !BoundedLexicon.Filipino.Contains(w) && !BoundedLexicon.English.Contains(w) && !BoundedLexicon.Filler.Contains(w)).Select(Stem).ToList();
            f.Proper = ProperWords(split);
            return f;
        }
    }

    private static bool IsLocked(string token) =>
        token.Any(char.IsDigit) || (token.Length > 1 && token.All(char.IsUpper)) || InnerCapital().IsMatch(token);

    // Order is only enforced for identifiers (letters and digits together) and dates; bare numbers, units and acronyms move freely,
    // because terse notes ("RAM-08: installed 2 modules") are routinely reordered into sentences. Their pairing is checked as quantities.
    private static bool IsIdentifier(string token) => token.Any(char.IsLetter) && token.Any(char.IsDigit);

    private static List<string> Repeated(string norm, (string Key, Regex Pattern)[] cues) =>
        cues.SelectMany(c => Enumerable.Repeat(c.Key, c.Pattern.Matches(norm).Count)).ToList();

    // First three letters of the month, so "15 March 2026" and "March 15, 2026" are the same date.
    private static List<string> Dates(string text)
    {
        var found = new List<(int At, string Key)>();
        foreach (var re in new[] { BoundedLexicon.Iso, BoundedLexicon.Dmy, BoundedLexicon.Time })
            found.AddRange(re.Matches(text).Select(m => (m.Index, Regex.Replace(m.Value.ToLowerInvariant(), @"\s", ""))));
        foreach (Match m in BoundedLexicon.MonthDate.Matches(text))
        {
            var (day, month, day2, year) = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
            if (day.Length + day2.Length + year.Length == 0) continue; // a bare month name is a word, not a date
            if (month.ToLowerInvariant() is "may" or "mayo" && day.Length + year.Length == 0) continue; // "na may 4 GB" is not 4 May
            found.Add((m.Index, $"{BoundedLexicon.MonthKey(month)}-{(day.Length > 0 ? day : day2)}-{year}"));
        }
        return found.OrderBy(x => x.At).Select(x => x.Key).ToList();
    }

    // Capitalised words that do not start a sentence or clause (after . ! ? : ; or a line break), lower-cased; role words are tracked separately.
    private static List<string> ProperWords(string split)
    {
        var result = new List<string>();
        foreach (Match m in Words().Matches(split))
        {
            if (m.Value.Length < 2 || !char.IsUpper(m.Value[0]) || m.Value.Skip(1).Any(char.IsUpper) || BoundedLexicon.Role.IsMatch(m.Value)) continue;
            var i = m.Index - 1;
            while (i >= 0 && (split[i] == ' ' || split[i] == '\t')) i--;
            if (i < 0 || ".!?:;\r\n".Contains(split[i])) continue;
            result.Add(m.Value.ToLowerInvariant().Replace("'", ""));
        }
        return result;
    }

    // Suffix strip plus a five-letter prefix, so tested/testing/tests (or module/modules) count as the same content word.
    private static string Stem(string word)
    {
        foreach (var suffix in new[] { "ing", "ed", "es", "s", "e" })
            if (word.Length - suffix.Length >= 3 && word.EndsWith(suffix, StringComparison.Ordinal)) { word = word[..^suffix.Length]; break; }
        return word.Length > 5 ? word[..5] : word;
    }
}
