using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

// Word lists behind BoundedFidelity. Deliberately small English and Filipino lexicons: they catch the usual ways a documentation
// rewrite flips a fact, not every way. Anything outside them is invisible to the guard; human review remains mandatory.
internal static class BoundedLexicon
{
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
    public static Regex R(string pattern) => new(pattern, Opts);

    // Equivalent spellings collapse before cues are counted, so a harmless respelling never looks like a lost cue.
    public static readonly (Regex Pattern, string To)[] Canonical =
    [
        (R("[‘’`´]"), "'"),
        (R(@"\buntested\b"), "not tested"),
        (R(@"(?<!\p{L})'?di(?!\p{L})"), "hindi"),
        (R(@"\bposibleng\b"), "possible"),
    ];

    // Negation is one class so "no help" -> "did not resolve" is accepted, but dropping or adding any negation is not.
    public static readonly Regex Negation = R(@"\b(?:not|no|never|without|cannot|none|nothing|nor|hindi|wala|walang|ayaw)\b|n't\b");

    public static readonly (string Key, Regex Pattern)[] Phrases =
    [
        ("hindi pa", R(@"\bhindi pa\b")), ("hindi pa tapos", R(@"\bhindi pa tapos\b")), ("hindi pa nasubukan", R(@"\bhindi pa nasubukan\b")),
        ("not tested", R(@"\bnot tested\b")), ("not yet", R(@"\bnot yet\b")), ("not sure", R(@"\bnot sure\b")), ("hindi sigurado", R(@"\bhindi sigurado\b")),
    ];

    public static readonly (string Key, Regex Pattern)[] Uncertainty =
    [
        ("possible", R(@"\b(?:possible|possibly)\b")), ("likely", R(@"\b(?:likely|probably)\b")), ("suspected", R(@"\bsuspect(?:ed|s)?\b")),
        ("appears", R(@"\b(?:appears?|seems?)\b")), ("baka", R(@"\bbaka\b")), ("siguro", R(@"\bsiguro\b")), ("parang", R(@"\bparang\b")),
    ];

    // "may" is also the Filipino word for "there is", so it only counts in text that does not read as Filipino.
    public static readonly Regex May = R(@"\b(?:may|might|maybe)\b");

    public static readonly (string Key, Regex Pattern)[] Status =
    [
        ("pending", R(@"\b(?:pending|awaiting|waiting|nakabinbin|naghihintay)\b")), ("ongoing", R(@"\b(?:ongoing|in progress)\b")),
        ("completed", R(@"\b(?:completed?|done|finished|performed)\b")), ("tested", R(@"\btested\b")), ("approved", R(@"\bapproved\b")),
        ("rejected", R(@"\brejected\b")), ("released", R(@"\breleased\b")), ("replaced", R(@"\breplaced\b")), ("fixed", R(@"\b(?:fixed|repaired)\b")),
        ("resolved", R(@"\bresolved\b")), ("passed", R(@"\bpassed\b")), ("failed", R(@"\bfailed\b")), ("tapos na", R(@"\btapos na\b")), ("subok na", R(@"\bsubok na\b")),
    ];

    // A rewrite may repeat these only as often as the source does.
    public static readonly (string Key, Regex Pattern)[] Forbidden =
    [
        ("confirmed", R(@"\bconfirmed\b")), ("defective", R(@"\bdefective\b")), ("caused by", R(@"\bcaused by\b")), ("root cause", R(@"\broot cause\b")),
        ("warranty approved", R(@"\bwarranty approved\b")), ("approved", R(@"\bapproved\b")), ("passed", R(@"\bpassed\b")), ("released", R(@"\breleased\b")),
        ("replaced", R(@"\breplaced\b")), ("fixed", R(@"\bfixed\b")), ("resolved", R(@"\bresolved\b")), ("recommend", R(@"\brecommend(?:s|ed|ation)?\b")),
        ("should replace", R(@"\bshould replace\b")), ("kailangang palitan", R(@"\bkailangang palitan\b")), ("na-approve", R(@"\bna-?approve\b")),
    ];

    public static readonly Regex NumberWord = R(@"\b(two|twice|dalawa(?:ng)?|three|tatlo(?:ng)?|four|apat|five|lima(?:ng)?|six|anim|seven|pito|eight|walo|nine|siyam|ten|sampu|eleven|twelve)\b");
    public static string NumberKey(string word) => word.ToLowerInvariant() switch
    {
        "two" or "twice" or "dalawa" or "dalawang" => "2",
        "three" or "tatlo" or "tatlong" => "3",
        "four" or "apat" => "4",
        "five" or "lima" or "limang" => "5",
        "six" or "anim" => "6",
        "seven" or "pito" => "7",
        "eight" or "walo" => "8",
        "nine" or "siyam" => "9",
        "ten" or "sampu" => "10",
        "eleven" => "11",
        _ => "12"
    };

    // Case-sensitive symbols (mV is not MV); the word units are matched case-insensitively and singularised.
    public static readonly Regex SymbolUnit = new(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)\s*(°\s?[CF]|%|[kKmMGTµ]?(?:V|A|W|Hz|B|Ω)|ms|mm|cm|km|kg|mg|rpm|dpi|s|m|g)(?![\p{L}\p{N}])", RegexOptions.CultureInvariant);
    public static readonly Regex WordUnit = R(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)\s*(volts?|amps?|watts?|ohms?|minutes?|mins?|seconds?|secs?|hours?|hrs?|days?|weeks?|months?|years?|units?|pcs|pieces?|minuto|oras|araw|linggo|buwan|taon|piraso)(?![\p{L}\p{N}])");

    public static readonly Regex Iso = R(@"\b\d{4}-\d{2}-\d{2}\b");
    public static readonly Regex Dmy = R(@"\b\d{1,2}[/.]\d{1,2}[/.]\d{2,4}\b|\b\d{1,2}-\d{1,2}-\d{4}\b");
    public static readonly Regex Time = R(@"\b\d{1,2}:\d{2}(?::\d{2})?(?:\s?[ap]m)?\b|\b\d{1,2}\s?[ap]m\b");
    private const string Months = "jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?|enero|pebrero|marso|abril|mayo|hunyo|hulyo|agosto|setyembre|oktubre|nobyembre|disyembre";
    public static readonly Regex MonthDate = R(@"(?:(?<![\p{L}\p{N}\-./:])(\d{1,2})(?:st|nd|rd|th)?\s+)?\b(" + Months + @")\b\.?(?:\s+(\d{1,2})(?:st|nd|rd|th)?\b)?(?:,?\s+(\d{4})\b)?");
    public static string MonthKey(string month) => month.ToLowerInvariant() switch
    {
        "enero" => "jan",
        "pebrero" => "feb",
        "marso" => "mar",
        "abril" => "apr",
        "mayo" => "may",
        "hunyo" => "jun",
        "hulyo" => "jul",
        "agosto" => "aug",
        "setyembre" => "sep",
        "oktubre" => "oct",
        "nobyembre" => "nov",
        "disyembre" => "dec",
        var m => m[..3]
    };

    public static readonly Regex Role = R(@"\b(technician|customer|requester|supplier|staff|tekniko|kliyente|humihiling)s?\b");

    // Function words only. Words that are both ("at", "may", "no") are left out of the language counts.
    public static readonly HashSet<string> Filipino = new(StringComparer.Ordinal)
    {
        "ang", "ng", "sa", "na", "pa", "ay", "mga", "ito", "nito", "para", "rin", "din", "ko", "mo", "namin", "natin", "niya", "nila", "kay", "kaya", "ngunit",
        "pero", "dahil", "kung", "ba", "lang", "naman", "noong", "bawat", "isa", "yung", "iyon", "dito", "doon", "mula", "hanggang", "habang", "pagkatapos",
        "bago", "hindi", "wala", "walang", "ayaw", "yan", "po", "niyang", "nang", "sila", "kami", "tayo", "siya",
    };
    public static readonly HashSet<string> English = new(StringComparer.Ordinal)
    {
        "the", "a", "an", "is", "are", "was", "were", "be", "been", "has", "have", "had", "of", "to", "in", "on", "for", "with", "by", "from", "as", "it", "its",
        "this", "that", "these", "those", "and", "or", "but", "did", "does", "do", "not", "no", "after", "before", "during", "while", "each", "which", "there",
        "their", "his", "her", "if", "than", "then", "when", "will", "would", "can", "could", "should", "been", "being", "also", "only",
    };
    // Filler a tidy rewrite adds freely; with the two lists above these are not "content" for the novelty ratio.
    public static readonly HashSet<string> Filler = new(StringComparer.Ordinal) { "remains", "remain", "remained", "still", "yet", "any", "all", "one", "who", "what", "how" };
}
