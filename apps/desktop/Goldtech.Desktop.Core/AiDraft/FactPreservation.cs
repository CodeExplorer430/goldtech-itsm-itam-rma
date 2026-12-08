using System.Text.RegularExpressions;

namespace Goldtech.Desktop.Core.AiDraft;

public enum FactKind
{
    /// <summary>Digits, dates, times, amounts, and small number words ("two", "twice").</summary>
    Number,

    /// <summary>Serial, asset tag, part or error-code-like tokens (letters mixed with digits, or digit groups joined by - _ /).</summary>
    Identifier,

    /// <summary>Negation in English or common Taglish ("not", "no", "never", "hindi", "walang").</summary>
    Negation,

    /// <summary>Tentative wording ("possible", "pending", "suspected", "baka", "siguro").</summary>
    Uncertainty,

    /// <summary>Certainty or outcome claims ("confirmed", "passed", "resolved", "defective").</summary>
    Certainty,
}

public enum FactChange
{
    /// <summary>In the original, missing (or fewer times) in the suggestion.</summary>
    MissingFromSuggestion,

    /// <summary>Only in the suggestion (or more times than in the original).</summary>
    OnlyInSuggestion,
}

/// <summary>One highlighted difference. Plain data for display; it proves nothing about truthfulness.</summary>
public sealed record FactHint(FactKind Kind, string Token, FactChange Change)
{
    public string Description => Change == FactChange.MissingFromSuggestion
        ? $"In your original but not in the suggestion: \"{Token}\" ({KindLabel})"
        : $"Only in the suggestion, not in your original: \"{Token}\" ({KindLabel})";

    private string KindLabel => Kind switch
    {
        FactKind.Number => "number or date",
        FactKind.Identifier => "identifier",
        FactKind.Negation => "negation",
        FactKind.Uncertainty => "uncertainty",
        _ => "certainty claim",
    };
}

/// <summary>
/// Deterministic, client-side, NON-AUTHORITATIVE fact-preservation aid (SPEC-005 FR-007). It compares fact-like tokens in the
/// original and the suggestion and lists differences for the technician to check. It never blocks, approves or scores a
/// suggestion; an empty result does not mean the suggestion is correct.
/// </summary>
public static partial class FactPreservation
{
    private static readonly HashSet<string> NumberWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "once", "twice", "thrice",
        "isa", "dalawa", "tatlo", "apat", "lima",
    };

    private static readonly HashSet<string> NegationWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "not", "no", "never", "none", "nothing", "neither", "nor", "without", "cannot", "can't", "couldn't", "didn't", "doesn't",
        "don't", "isn't", "wasn't", "weren't", "won't", "hasn't", "haven't", "hadn't", "aren't", "unable", "fails", "failed",
        "hindi", "hinde", "di", "wala", "walang", "wag", "huwag", "ayaw", "hnd",
    };

    private static readonly HashSet<string> UncertaintyWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "possible", "possibly", "maybe", "might", "could", "suspected", "suspect", "likely", "unlikely", "probably",
        "pending", "unverified", "untested", "unconfirmed", "yet", "intermittent", "intermittently", "seems", "appears",
        "baka", "siguro", "parang", "mukhang", "yata",
    };

    private static readonly HashSet<string> CertaintyWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "confirmed", "verified", "passed", "successful", "successfully", "resolved", "fixed", "repaired", "replaced",
        "defective", "faulty", "definitely", "certainly", "completed", "tested", "working", "functional", "diagnosed",
    };

    /// <summary>Returns differences in fact-like tokens between <paramref name="original"/> and <paramref name="suggestion"/>.</summary>
    public static IReadOnlyList<FactHint> Compare(string original, string suggestion)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(suggestion);
        var before = Facts(original);
        var after = Facts(suggestion);
        var hints = new List<FactHint>();
        AddDifferences(before, after, FactChange.MissingFromSuggestion, hints);
        AddDifferences(after, before, FactChange.OnlyInSuggestion, hints);
        return hints;
    }

    /// <summary>Classifies one token, or null when it is not fact-like.</summary>
    public static FactKind? Classify(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var t = token.Replace('’', '\'');
        if (NegationWords.Contains(t))
        {
            return FactKind.Negation;
        }

        if (UncertaintyWords.Contains(t))
        {
            return FactKind.Uncertainty;
        }

        if (CertaintyWords.Contains(t))
        {
            return FactKind.Certainty;
        }

        if (NumberWords.Contains(t) || NumberLike().IsMatch(t))
        {
            return FactKind.Number;
        }

        var hasDigit = t.Any(char.IsDigit);
        var hasLetter = t.Any(char.IsLetter);
        return hasDigit && (hasLetter || t.IndexOfAny(['-', '_', '/']) >= 0) ? FactKind.Identifier : null;
    }

    private static Dictionary<string, (FactKind Kind, string Display, int Count)> Facts(string text)
    {
        var facts = new Dictionary<string, (FactKind Kind, string Display, int Count)>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Token().Matches(text))
        {
            var token = match.Value.Replace('’', '\'');
            if (Classify(token) is not { } kind)
            {
                continue;
            }

            facts[token] = facts.TryGetValue(token, out var existing) ? existing with { Count = existing.Count + 1 } : (kind, token, 1);
        }

        return facts;
    }

    private static void AddDifferences(
        Dictionary<string, (FactKind Kind, string Display, int Count)> from,
        Dictionary<string, (FactKind Kind, string Display, int Count)> to,
        FactChange change,
        List<FactHint> hints)
    {
        foreach (var (key, fact) in from)
        {
            var remaining = fact.Count - (to.TryGetValue(key, out var other) ? other.Count : 0);
            if (remaining > 0)
            {
                hints.Add(new FactHint(fact.Kind, fact.Display, change));
            }
        }
    }

    // A word: letters/digits, optionally joined by ' - _ / . : (so "can't", "SN-4471X", "10:30", "2026-11-02", "1.5" stay whole).
    [GeneratedRegex(@"[\p{L}\p{N}](?:[\p{L}\p{N}'’\-_/.:]*[\p{L}\p{N}])?")]
    private static partial Regex Token();

    [GeneratedRegex(@"^\d+(?:[.,:/\-]\d+)*$")]
    private static partial Regex NumberLike();
}
