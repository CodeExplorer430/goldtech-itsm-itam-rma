using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

// Everything BoundedFidelity compares, extracted once per text. Heuristic extraction: see BoundedFidelity for what it cannot see.
internal sealed partial class BoundedFacts
{
    [GeneratedRegex(@"\[redacted\]|[\p{L}\p{N}]+(?:[-./:][\p{L}\p{N}]+)*", RegexOptions.CultureInvariant)] private static partial Regex Tokens();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])(naka|nag|na|ma|mag|pa|pag|i)-(\p{L}+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex TaglishHyphen();
    [GeneratedRegex(@"(?<![\p{L}\p{N}\-./:])([1-9]\d*(?:[.,]\d+)?)\s*[xX×]\s*(\d+(?:[.,]\d+)?)(?=(?:[\s-]?(?:[kKMGT]B|[kmgt]b|[kKMGT]bps|[kmgt]bps|[kKmMGT]?(?:V|A|W|Hz)|ms|mm|cm|km|kg|mg|rpm|dpi|inch(?:es)?))(?![\p{L}\p{N}\-/:])|(?![\p{L}\p{N}]|[-./:][\p{L}\p{N}]))", RegexOptions.CultureInvariant)] private static partial Regex MultiplicationQuantity();
    [GeneratedRegex(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)(?=\p{L})", RegexOptions.CultureInvariant)] private static partial Regex DigitThenLetter();
    [GeneratedRegex(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)-(?=(?:[kKMGT]B|[kmgt]b|[kKMGT]bps|[kmgt]bps|[kKmMGT]?(?:V|A|W|Hz)|ms|mm|cm|km|kg|mg|rpm|dpi|minutes?|mins?|seconds?|secs?|hours?|hrs?|days?|weeks?|months?|years?|volts?|amps?|watts?|ohms?|inch(?:es)?|(?:kilo|mega|giga|tera)bytes?|minuto|oras|araw)(?![\p{L}\p{N}\-/:]))", RegexOptions.CultureInvariant)] private static partial Regex HyphenatedQuantity();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])[-+]\d+(?:\.\d+)?", RegexOptions.CultureInvariant)] private static partial Regex Signed();
    // A comparison or sign symbol together with the number next to it, so "<5" and ">40" cannot trade places.
    [GeneratedRegex(@"[<>=≤≥≈≠±~]\s?(?:[-+]?\d+(?:[.,]\d+)?)?|\?", RegexOptions.CultureInvariant)] private static partial Regex Symbols();
    [GeneratedRegex(@"\p{L}[\p{L}']*", RegexOptions.CultureInvariant)] private static partial Regex Words();
    [GeneratedRegex(@"\p{Ll}\p{Lu}", RegexOptions.CultureInvariant)] private static partial Regex InnerCapital();
    [GeneratedRegex(@"\s", RegexOptions.CultureInvariant)] private static partial Regex Space();

    public List<string> Locked = [], Quantities = [], Signed_ = [], Symbols_ = [], NumberWords = [], Units = [], Dates = [], Roles = [], Bindings = [];
    public List<string> Negation = [], Uncertainty = [], Modality = [], Quantifiers = [], Status = [], ActionStates = [], Proper = [], AllWords = [], Content = [], NoveltyContent = [];
    public Dictionary<string, int> Forbidden = [];
    public HashSet<string> WordSet = [];
    public double? FilipinoShare;
    public int Attribution;

    // Normalizes safe typographic spaces, non-breaking hyphens and curly apostrophes to plain ASCII so ISO-80000 spacing (4 GB) and smart quotes (won’t) match source scalars and contractions.
    public static string NormalizeTypography(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
            sb.Append(c switch
            {
                '\u00A0' or '\u2002' or '\u2003' or '\u2004' or '\u2005' or '\u2006' or '\u2007' or '\u2009' or '\u202F' => ' ',
                '\u2011' => '-',
                '\u2018' or '\u2019' => '\'',
                _ => c
            });
        return sb.ToString();
    }

    // Minus and dash variants, typographic spaces/apostrophes and fullwidth signs are folded to their ASCII forms first, so "−5" is the signed number -5.
    private static string Fold(string text)
    {
        var normalized = NormalizeTypography(text);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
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
        token == "[redacted]" || token.Any(char.IsDigit) || (token.Length > 1 && token.All(char.IsUpper)) || InnerCapital().IsMatch(token);

    // Order is only enforced for identifiers (letters and digits together) and dates; bare numbers, units and acronyms move freely,
    // because terse notes ("RAM-08: installed 2 modules") are routinely reordered into sentences. Their pairing is checked as quantities.
    public static bool IsIdentifier(string token) => token.Any(char.IsLetter) && token.Any(char.IsDigit);

    // Uppercase alpha prefix before '-' of any hyphenated identifier (e.g. "RAM" from "RAM-08", "PSU" from "PSU-01").
    public static HashSet<string> DerivedAcronyms(IEnumerable<string> lockedTokens)
    {
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in lockedTokens)
        {
            if (!IsIdentifier(token)) continue;
            var dash = token.IndexOf('-');
            if (dash >= 2)
            {
                var prefix = token[..dash];
                if (prefix.All(char.IsUpper)) prefixes.Add(prefix);
            }
        }
        return prefixes;
    }

    public static BoundedFacts Of(string raw)
    {
        var text = Fold(raw);
        var f = new BoundedFacts();
        var split = TaglishHyphen().Replace(HyphenatedQuantity().Replace(DigitThenLetter().Replace(MultiplicationQuantity().Replace(text, "$1 x $2"), "$1 "), "$1 "), "$1 $2");
        var tokens = Tokens().Matches(split);
        f.Locked = tokens.Select(m => m.Value).Where(IsLocked).ToList();
        f.Bindings = Bindings_(split, tokens);
        f.Signed_ = Signed().Matches(split).Select(m => m.Value).ToList();
        f.Symbols_ = Symbols().Matches(split).Select(m => Space().Replace(m.Value, "").Replace(',', '.')).ToList();
        var symbolMatches = BoundedLexicon.SymbolUnit.Matches(split);
        foreach (Match m in symbolMatches)
            if (m.Groups[2].Value is "kb" or "mb" or "gb" or "tb") f.Locked.Add(m.Groups[2].Value.ToUpperInvariant());
        f.Quantities = symbolMatches.Select(m => (m.Index, Key: m.Groups[1].Value.Replace(',', '.') + " " + NormalizeSymbolUnit(m.Groups[2].Value)))
            .Concat(BoundedLexicon.WordUnit.Matches(split).Select(m => (m.Index, Key: m.Groups[1].Value.Replace(',', '.') + " " + Singular(m.Groups[2].Value))))
            .OrderBy(x => x.Index).Select(x => x.Key).ToList();
        f.Units = BoundedLexicon.UnitToken.Matches(split).Select(m => NormalizeUnitToken(m.Value)).ToList();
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
        f.Attribution = BoundedLexicon.Attribution.Matches(norm).Count;
        var mayRegex = filipino > 0 ? BoundedLexicon.MayTaglish : BoundedLexicon.MayEnglish;
        f.Uncertainty.AddRange(Enumerable.Repeat("possible", mayRegex.Matches(norm).Count));
        f.Modality = Repeated(norm, BoundedLexicon.Modality);
        f.Quantifiers = Repeated(norm, BoundedLexicon.Quantifiers);
        f.Status = Repeated(norm, BoundedLexicon.Status);
        f.ActionStates = BoundedLexicon.ActionStates.Where(c => CountMatches(norm, c) > 0).Select(c => c.Key).ToList();
        f.Forbidden = BoundedLexicon.Forbidden.ToDictionary(x => x.Key, x => CountMatches(norm, x));
        f.Roles = BoundedLexicon.Role.Matches(norm).Select(m => m.Groups[1].Value).ToList();
        f.AllWords = words;
        f.WordSet = words.ToHashSet();
        var allowFilipino = filipino > 0 || words.Any(w => w.StartsWith("naka", StringComparison.Ordinal) || w.StartsWith("nag", StringComparison.Ordinal));
        var contentWords = words.Where(w => w.Length >= 3 && !BoundedLexicon.Filipino.Contains(w) && !BoundedLexicon.English.Contains(w) && !BoundedLexicon.Filler.Contains(w) && !BoundedLexicon.IsNumberWord(w)).ToList();
        f.Content = contentWords.Select(w => Stem(w, allowFilipino)).ToList();
        f.NoveltyContent = contentWords.Where(w => !BoundedLexicon.NeutralEditorial.Contains(w)).Select(w => Stem(w, allowFilipino)).ToList();
        f.Proper = ProperWords(split);
        return f;
    }

    private static string NormalizeSymbolUnit(string unit)
    {
        var compact = Space().Replace(unit, "");
        return compact.ToLowerInvariant() switch
        {
            "kbps" or "mbps" or "gbps" or "tbps" => compact.ToLowerInvariant(),
            "kb" or "mb" or "gb" or "tb" => compact.ToUpperInvariant(),
            _ => compact
        };
    }

    private static string NormalizeUnitToken(string unit)
    {
        var compact = Space().Replace(unit, "");
        return compact.ToLowerInvariant() switch
        {
            "kbps" or "mbps" or "gbps" or "tbps" => compact.ToLowerInvariant(),
            "kb" or "mb" or "gb" or "tb" => compact.ToUpperInvariant(),
            "ms" or "mm" or "cm" or "km" or "kg" or "mg" or "rpm" or "dpi" or "s" or "m" or "g" => compact,
            _ => compact.All(char.IsLower) ? Singular(compact) : compact
        };
    }

    private static string Singular(string unit) => unit.ToLowerInvariant() switch
    {
        var u when u.EndsWith("ses", StringComparison.Ordinal) || u.EndsWith("xes", StringComparison.Ordinal) || u.EndsWith("zes", StringComparison.Ordinal) || u.EndsWith("ches", StringComparison.Ordinal) || u.EndsWith("shes", StringComparison.Ordinal) => u[..^2],
        var u when u.EndsWith('s') => u[..^1],
        var u => u
    };

    // "from PC-004 to SSD-01": an identifier or number straight after a directional word keeps that word.
    private static List<string> Bindings_(string text, MatchCollection tokens)
    {
        var result = new List<string>();
        for (var i = 1; i < tokens.Count; i++)
        {
            var (prev, cur) = (tokens[i - 1], tokens[i]);
            var prevWord = prev.Value.ToLowerInvariant();
            var isStrictDirection = prevWord is "from" or "to" or "into" or "onto";
            if ((isStrictDirection ? IsLocked(cur.Value) : IsIdentifier(cur.Value)) && BoundedLexicon.Directional.Contains(prevWord) && text[(prev.Index + prev.Length)..cur.Index].All(char.IsWhiteSpace))
                result.Add(prevWord + "|" + cur.Value);
        }
        return result;
    }

    private static int CountMatches(string norm, Cue cue)
    {
        if (!cue.IgnoreWhenNegated) return cue.Pattern.Matches(norm).Count;
        var count = 0;
        foreach (Match m in cue.Pattern.Matches(norm))
            if (!BoundedLexicon.IsNegatedBefore(norm, m.Index)) count++;
        return count;
    }

    private static List<string> Repeated(string norm, Cue[] cues) =>
        cues.SelectMany(c => Enumerable.Repeat(c.Key, CountMatches(norm, c))).ToList();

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

    // Capitalised words that do not start a sentence or clause (after . ! ? : ; ( - or a line break), lower-cased; role words are tracked separately.
    private static List<string> ProperWords(string split)
    {
        var result = new List<string>();
        foreach (Match m in Words().Matches(split))
        {
            if (m.Value.Length < 2 || !char.IsUpper(m.Value[0]) || m.Value.Skip(1).Any(char.IsUpper) || BoundedLexicon.Role.IsMatch(m.Value)) continue;
            var i = m.Index - 1;
            while (i >= 0 && (split[i] == ' ' || split[i] == '\t')) i--;
            if (i < 0 || ".!?:;\r\n(-–".Contains(split[i])) continue;
            result.Add(m.Value.ToLowerInvariant().Replace("'", ""));
        }
        return result;
    }

    private static bool IsVowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u';

    private static bool TryStripFilipinoPrefix(string word, out string stem)
    {
        foreach (var (prefix, minRem) in new[] { ("naka", 3), ("nag", 3), ("mag", 3), ("pag", 3), ("nai", 4), ("mai", 4), ("pai", 4), ("na", 4), ("ma", 4), ("pa", 4) })
            if (word.Length - prefix.Length >= minRem && word.StartsWith(prefix, StringComparison.Ordinal)) { stem = word[prefix.Length..]; return true; }
        if (word.Length >= 5 && word[0] == 'i' && !IsVowel(word[1])
            && !word.StartsWith("in", StringComparison.Ordinal) && !word.StartsWith("iss", StringComparison.Ordinal)
            && !word.StartsWith("id", StringComparison.Ordinal) && !word.StartsWith("im", StringComparison.Ordinal)
            && !word.Equals("item", StringComparison.Ordinal) && !word.Equals("items", StringComparison.Ordinal))
        { stem = word[1..]; return true; }
        if (word.Length >= 6 && word.StartsWith("um", StringComparison.Ordinal) && IsVowel(word[2])) { stem = word[2..]; return true; }
        stem = word;
        return false;
    }

    private static bool TryStripFilipinoInfix(string word, out string stem)
    {
        if (word.Length >= 6 && !IsVowel(word[0]) && !word.StartsWith("minut", StringComparison.Ordinal)
            && !word.StartsWith("finis", StringComparison.Ordinal) && !word.StartsWith("windo", StringComparison.Ordinal)
            && !word.StartsWith("binar", StringComparison.Ordinal) && !word.StartsWith("linux", StringComparison.Ordinal))
        {
            if (word.AsSpan(1, 2).SequenceEqual("in") && IsVowel(word[3])) { stem = string.Concat(word.AsSpan(0, 1), word.AsSpan(3)); return true; }
            if (word.AsSpan(1, 2).SequenceEqual("um") && IsVowel(word[3])) { stem = string.Concat(word.AsSpan(0, 1), word.AsSpan(3)); return true; }
        }
        stem = word;
        return false;
    }

    private static bool TryStripFilipinoSuffix(string word, out string stem)
    {
        if (word.Length - 3 >= 3 && word.EndsWith("han", StringComparison.Ordinal)) { stem = word[..^3]; return true; }
        if (word.Length - 2 >= 3 && word.EndsWith("an", StringComparison.Ordinal) && word[^3] is not ('e' or 'i' or 'a')) { stem = word[..^2]; return true; }
        if (word.Length - 2 >= 3 && word.EndsWith("in", StringComparison.Ordinal) && word[^3] is not ('a' or 'e' or 'o')) { stem = word[..^2]; return true; }
        stem = word;
        return false;
    }

    // Filipino morphology normalization + English suffix strip + five-letter prefix, so conjugated forms share a content stem.
    public static string Stem(string word) => Stem(word, allowFilipino: true);

    private static string Stem(string word, bool allowFilipino)
    {
        if (allowFilipino)
        {
            if (TryStripFilipinoPrefix(word, out var prefixed)) word = prefixed;
            else if (TryStripFilipinoInfix(word, out var infixed)) word = infixed;
            if (word.Length >= 6 && word[0] == word[2] && IsVowel(word[1]) && word[1] == word[3]) word = word[2..];
            if (TryStripFilipinoSuffix(word, out var suffixed)) word = suffixed;
        }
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
