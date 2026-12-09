using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

// Everything BoundedFidelity compares, extracted once per text. Heuristic extraction: see BoundedFidelity for what it cannot see.
internal sealed partial class BoundedFacts
{
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[-./:][\p{L}\p{N}]+)*", RegexOptions.CultureInvariant)] private static partial Regex Tokens();
    [GeneratedRegex(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)(?=\p{L})", RegexOptions.CultureInvariant)] private static partial Regex DigitThenLetter();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])[-+]\d+(?:\.\d+)?", RegexOptions.CultureInvariant)] private static partial Regex Signed();
    // A comparison or sign symbol together with the number next to it, so "<5" and ">40" cannot trade places.
    [GeneratedRegex(@"[<>=≤≥≈≠±~]\s?(?:[-+]?\d+(?:[.,]\d+)?)?|\?", RegexOptions.CultureInvariant)] private static partial Regex Symbols();
    [GeneratedRegex(@"\p{L}[\p{L}']*", RegexOptions.CultureInvariant)] private static partial Regex Words();
    [GeneratedRegex(@"\p{Ll}\p{Lu}", RegexOptions.CultureInvariant)] private static partial Regex InnerCapital();
    [GeneratedRegex(@"\s", RegexOptions.CultureInvariant)] private static partial Regex Space();

    public List<string> Locked = [], Quantities = [], Signed_ = [], Symbols_ = [], NumberWords = [], Units = [], Dates = [], Roles = [], Bindings = [];
    public List<string> Negation = [], Uncertainty = [], Modality = [], Quantifiers = [], Status = [], Proper = [], AllWords = [], Content = [];
    public Dictionary<string, int> Forbidden = [];
    public HashSet<string> WordSet = [];
    public double? FilipinoShare;

    // Minus and dash variants and fullwidth signs are folded to their ASCII forms first, so "−5" is the signed number -5.
    private static string Fold(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            sb.Append(c switch
            {
                '−' or '‐' or '‑' or '‒' or '–' or '—' or '―' or '﹣' or '－' => '-',
                '＜' => '<',
                '＞' => '>',
                '＝' => '=',
                '＋' => '+',
                '？' => '?',
                _ => c
            });
        return sb.ToString();
    }

    public static bool IsLocked(string token) =>
        token.Any(char.IsDigit) || (token.Length > 1 && token.All(char.IsUpper)) || InnerCapital().IsMatch(token);

    // Order is only enforced for identifiers (letters and digits together) and dates; bare numbers, units and acronyms move freely,
    // because terse notes ("RAM-08: installed 2 modules") are routinely reordered into sentences. Their pairing is checked as quantities.
    public static bool IsIdentifier(string token) => token.Any(char.IsLetter) && token.Any(char.IsDigit);

    public static BoundedFacts Of(string raw)
    {
        var text = Fold(raw);
        var f = new BoundedFacts();
        var split = DigitThenLetter().Replace(text, "$1 ");
        var tokens = Tokens().Matches(split);
        f.Locked = tokens.Select(m => m.Value).Where(IsLocked).ToList();
        f.Bindings = Bindings_(split, tokens);
        f.Signed_ = Signed().Matches(split).Select(m => m.Value).ToList();
        f.Symbols_ = Symbols().Matches(split).Select(m => Space().Replace(m.Value, "").Replace(',', '.')).ToList();
        f.Quantities = BoundedLexicon.SymbolUnit.Matches(split).Select(m => (m.Index, Key: m.Groups[1].Value.Replace(',', '.') + " " + Space().Replace(m.Groups[2].Value, "")))
            .Concat(BoundedLexicon.WordUnit.Matches(split).Select(m => (m.Index, Key: m.Groups[1].Value.Replace(',', '.') + " " + Singular(m.Groups[2].Value))))
            .OrderBy(x => x.Index).Select(x => x.Key).ToList();
        f.Units = BoundedLexicon.UnitToken.Matches(split).Select(m => m.Value.All(char.IsLower) ? Singular(m.Value) : m.Value).ToList();
        f.Dates = FindDates(text);
        var norm = text.ToLowerInvariant();
        foreach (var (pattern, to) in BoundedLexicon.Canonical) norm = pattern.Replace(norm, to);
        f.NumberWords = BoundedLexicon.NumberWord.Matches(norm).Select(m => BoundedLexicon.NumberKey(m.Value)).ToList();
        var words = Words().Matches(norm).Select(m => m.Value.Replace("'", "")).ToList();
        var filipino = words.Count(BoundedLexicon.Filipino.Contains);
        var english = words.Count(BoundedLexicon.English.Contains);
        f.FilipinoShare = filipino + english == 0 ? null : (double)filipino / (filipino + english);
        f.Negation = Repeated(norm, BoundedLexicon.Negation);
        f.Uncertainty = Repeated(norm, BoundedLexicon.Uncertainty);
        if (f.FilipinoShare is null or < 0.5) f.Uncertainty.AddRange(Enumerable.Repeat("may", BoundedLexicon.May.Matches(norm).Count));
        f.Modality = Repeated(norm, BoundedLexicon.Modality);
        f.Quantifiers = Repeated(norm, BoundedLexicon.Quantifiers);
        f.Status = Repeated(norm, BoundedLexicon.Status);
        f.Forbidden = BoundedLexicon.Forbidden.ToDictionary(x => x.Key, x => x.Pattern.Matches(norm).Count);
        f.Roles = BoundedLexicon.Role.Matches(norm).Select(m => m.Groups[1].Value).ToList();
        f.AllWords = words;
        f.WordSet = words.ToHashSet();
        f.Content = words.Where(w => w.Length >= 3 && !BoundedLexicon.Filipino.Contains(w) && !BoundedLexicon.English.Contains(w) && !BoundedLexicon.Filler.Contains(w) && !BoundedLexicon.IsNumberWord(w)).Select(Stem).ToList();
        f.Proper = ProperWords(split);
        return f;
    }

    private static string Singular(string unit) => unit.ToLowerInvariant() switch { var u when u.EndsWith("es", StringComparison.Ordinal) && u != "pieces" => u[..^2], var u when u.EndsWith('s') => u[..^1], var u => u };

    // "from PC-004 to SSD-01": an identifier or number straight after a directional word keeps that word.
    private static List<string> Bindings_(string text, MatchCollection tokens)
    {
        var result = new List<string>();
        for (var i = 1; i < tokens.Count; i++)
        {
            var (prev, cur) = (tokens[i - 1], tokens[i]);
            if (IsLocked(cur.Value) && BoundedLexicon.Directional.Contains(prev.Value.ToLowerInvariant()) && text[(prev.Index + prev.Length)..cur.Index].All(char.IsWhiteSpace))
                result.Add(prev.Value.ToLowerInvariant() + "|" + cur.Value);
        }
        return result;
    }

    private static List<string> Repeated(string norm, Cue[] cues) =>
        cues.SelectMany(c => Enumerable.Repeat(c.Key, c.Pattern.Matches(norm).Count)).ToList();

    // First three letters of the month, so "15 March 2026" and "March 15, 2026" are the same date.
    private static List<string> FindDates(string text)
    {
        var found = new List<(int At, string Key)>();
        foreach (var re in new[] { BoundedLexicon.Iso, BoundedLexicon.Dmy, BoundedLexicon.Time })
            found.AddRange(re.Matches(text).Select(m => (m.Index, Space().Replace(m.Value.ToLowerInvariant(), ""))));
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
    public static string Stem(string word)
    {
        foreach (var suffix in new[] { "ing", "ed", "es", "s", "e" })
            if (word.Length - suffix.Length >= 3 && word.EndsWith(suffix, StringComparison.Ordinal)) { word = word[..^suffix.Length]; break; }
        return word.Length > 5 ? word[..5] : word;
    }

    // Format, control (other than line breaks and tabs), private-use and lone surrogate characters: invisible or direction-changing text.
    public static HashSet<int> Hidden(string text)
    {
        var found = new HashSet<int>();
        for (var i = 0; i < text.Length; i++)
        {
            int code = text[i];
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { code = char.ConvertToUtf32(text[i], text[i + 1]); i++; }
            var category = CharUnicodeInfo.GetUnicodeCategory(code);
            if ((category == UnicodeCategory.Control && code is not ('\n' or '\t' or '\r')) || category is UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate or UnicodeCategory.OtherNotAssigned) found.Add(code);
        }
        return found;
    }
}
