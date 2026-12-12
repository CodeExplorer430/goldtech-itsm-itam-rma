using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

internal readonly record struct Cue(string Key, Regex Pattern, bool IgnoreWhenNegated = false);

// Word lists behind BoundedFidelity. Deliberately small English and Filipino lexicons: they catch the usual ways a documentation
// rewrite flips a fact, not every way. Anything outside them is invisible to the guard; human review remains mandatory.
internal static class BoundedLexicon
{
    private const RegexOptions Opts = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Compiled;
    public static Regex R(string pattern) => new(pattern, Opts);
    private static Cue C(string key, string pattern, bool ignoreWhenNegated = false) => new(key, R(pattern), ignoreWhenNegated);

    // Equivalent spellings and English contractions collapse before cues and words are extracted, so harmless contractions or
    // respellings never look like lost cues or spurious content words.
    public static readonly (Regex Pattern, string To)[] Canonical =
    [
        (R("[‘’`´]"), "'"),
        (R(@"\bwon't\b"), "will not"),
        (R(@"\bcan't\b|\bcannot\b"), "can not"),
        (R(@"\bshan't\b"), "shall not"),
        (R(@"\bdidn't\b"), "did not"),
        (R(@"\bdoesn't\b"), "does not"),
        (R(@"\bdon't\b"), "do not"),
        (R(@"\bisn't\b"), "is not"),
        (R(@"\baren't\b"), "are not"),
        (R(@"\bwasn't\b"), "was not"),
        (R(@"\bweren't\b"), "were not"),
        (R(@"\bhasn't\b"), "has not"),
        (R(@"\bhaven't\b"), "have not"),
        (R(@"\bhadn't\b"), "had not"),
        (R(@"\bshouldn't\b"), "should not"),
        (R(@"\bcouldn't\b"), "could not"),
        (R(@"\bwouldn't\b"), "would not"),
        (R(@"\bmustn't\b"), "must not"),
        (R(@"\buntested\b"), "not tested"),
        (R(@"\b(?:maybe|posibleng|posible)\b"), "possible"),
        (R(@"\bauthori[sz]ed\b"), "authorized"),
        (R(@"\bneed(?:s|ed)?\b|\bkailangan\b"), "need"),
        (R(@"\bapp(s)?\b"), "application$1"),
        (R(@"\btemp\b"), "temperature"),
        (R(@"\bpag\b(?!-)"), "kapag"),
        (R(@"\bpero\b"), "ngunit"),
        (R(@"\blang\b"), "lamang"),
        (R(@"\bno help\b"), "did not help"),
        (R(@"\bdahilan\b"), "sanhi"),
        (R(@"\btiyak\b"), "sigurado"),
        (R(@"\bitim\b(?=(?:\s+(?:na|ang))?\s+screen\b)"), "black"),
    ];

    // English negation is one class ("no help" -> "did not resolve" is fine). Filipino negative-outcome cues
    // (hindi/di/'di/wala/walang) share the fil-neg class; ayaw (refuses) stays distinct, and English neg vs fil-neg stay apart.
    private const string Hindi = @"(?<!\p{L})'?(?:hindi|di)(?!\p{L})";
    private const string FilNeg = @"(?:" + Hindi + @"|\bwala(?:ng)?\b)";
    private const string EncliticNoPa = @"(?:\s+(?:ito|iyan|iyon|naman|rin|din|muna)){0,3}";
    private const string Enclitic = @"(?:\s+(?:ito|iyan|iyon|naman|rin|din|muna|pa)){0,3}";
    public static readonly Cue[] Negation =
    [
        C("neg", @"\b(?:not|no|never|without|none|nothing|nor)\b|n't\b"),
        C("fil-neg", FilNeg),
        C("ayaw", @"\bayaw\b"),
        C("hindi pa", Hindi + EncliticNoPa + @"\s+pa\b(?!" + EncliticNoPa + @"\s+(?:sigurado|tiyak|sure)\b)"),
        C("hindi pa tapos", Hindi + EncliticNoPa + @"\s+pa" + EncliticNoPa + @"\s+(?:tapos|natapos|done|nagawa)\b"),
        C("hindi pa nasubukan", Hindi + EncliticNoPa + @"\s+pa" + EncliticNoPa + @"\s+nasubukan\b"),
        C("not tested", @"\bnot\s+(?:yet\s+)?(?:been\s+)?tested\b"),
        C("not yet", @"\bnot\s+yet\b|\bnot\s+(?:been\s+)?(?:\p{L}+\s+){1,3}yet\b"),
        C("not sure", @"\bnot sure\b"),
        C("hindi sigurado", Hindi + Enclitic + @"\s+(?:sigurado|tiyak|sure)\b"),
    ];

    // Uncertainty and qualifiers: dropping any of them makes a claim firmer than the source.
    // Equivalent possibility-level cues (possible/possibly/perhaps/baka/maaaring/marahil/siguro/yata) share the "possible" class so formal Filipino edits ("baka" -> "maaaring"/"posibleng") preserve uncertainty without relaxing omission checks.
    public static readonly Cue[] Uncertainty =
    [
        C("possible", @"\b(?:possible|possibly|perhaps|baka|siguro|yata|marahil|maaaring?)\b"), C("likely", @"\b(?:likely|probably)\b"), C("suspected", @"\b(?:suspect(?:ed|s)?|hinala|hinihinala(?:ng)?|pinaghihinalaa(?:n|ng))\b"),
        C("appears", @"\b(?:appears?|seems?)\b"), C("parang", @"\b(?:parang|tila|mukhang)\b"),
        C("intermittent", @"\bintermittent(?:ly)?\b"), C("unknown", @"\bunknown\b"), C("unclear", @"\bunclear\b"), C("unconfirmed", @"\bunconfirmed\b"),
        C("partial", @"\bpartial(?:ly)?\b"), C("zero", @"\bzero\b"), C("could", @"\bcould\b"),
    ];

    // Attribution cues: if present in source, the rewrite must keep reported/observed attribution rather than stating it as unattributed fact.
    public static readonly Regex Attribution = R(@"\b(?:reported|stated|noted|claimed|alleged|observed|according to|iniulat|nabanggit|ni-?report|inireport|sabi ng|ayon sa|ayon kay)\b");

    // "may" is also the Filipino word for "there is". When Filipino words are present, require explicit English uncertainty phrasing.
    public static readonly Regex MayEnglish = R(@"\b(?:might|may(?!\s+\d))\b");
    public static readonly Regex MayTaglish = R(@"\b(?:might|may\s+(?:not\s+)?(?:still\s+)?(?:be|have|indicate|need|fail|cause))\b");

    // Obligation, future, plan and condition. The future and planned forms are one cue, so "to be replaced" cannot become "was replaced".
    public static readonly Cue[] Modality =
    [
        C("should", @"\bshould\b"), C("must", @"\bmust\b"), C("can", @"\bcan\b"), C("would", @"\bwould\b"), C("need", @"\bneed\b"), C("dapat", @"\bdapat\b"),
        C("if", @"\bif\b"), C("only", @"\bonly\b"),
        C("future", @"\b(?:will(?: be)?|shall|going to be|to be|planned|scheduled|expected)\b|\b(?:susubukan|gagawin|isasagawa|iche-?check|i-?test|ite-?test)" + EncliticNoPa + @"\s+pa\b|\bsusuriin(?:" + EncliticNoPa + @"\s+pa|\s+(?:ito|iyan|iyon|naman|rin|din|muna))?\b|\bnakatakda(?:ng)?\s+(?:suriin|isagawa|gawin|subukan)\b"),
    ];

    public static readonly Cue[] Quantifiers = [C("some", @"\bsome\b"), C("any", @"\bany\b"), C("all", @"\ball\b"), C("every", @"\bevery\b"), C("one", @"\bone\b")];

    // Completion/outcome verbs are ignored when immediately negated ("has not resolved", "hindi naayos") so they are not flagged as completed.
    // Checked only at actual match positions via NegationPrefix instead of lookbehind-first regexes, keeping long-note scans fast.
    public static readonly Regex NegationPrefix = R(@"(?:\b(?:not|never|no)\s+(?:(?:yet\s+)?been\s+|yet\s+)?|(?:" + Hindi + @"|\bwala(?:ng)?\b)(?:\s+(?:pa|ito|iyan|iyon|naman|rin|din|muna)){0,3}\s+)\z");
    public static bool IsNegatedBefore(string text, int index)
    {
        if (index <= 0) return false;
        var start = Math.Max(0, index - 64);
        return NegationPrefix.IsMatch(text.AsSpan(start, index - start));
    }

    public static readonly Cue[] Status =
    [
        C("pending", @"\b(?:pending|awaiting|waiting|nakabinbin|naghihintay)\b"), C("ongoing", @"\b(?:ongoing|in progress)\b"),
        C("completed", @"\b(?:completed?|done|finished|performed|nakumpleto|kumpleto\s+na|naisagawa|isinagawa)\b", true), C("tested", @"\btested\b"), C("approved", @"\b(?:approved|aprubado(?:ng)?|inaprubahan|naaprubahan|pinahintulutan)\b", true),
        C("rejected", @"\brejected\b"), C("released", @"\breleased\b"), C("replaced", @"\breplaced\b"), C("fixed", @"\b(?:fixed|repaired|naayos|nakumpuni|naikumpuni|nalutas|na-?repair|na-?fix|ayos\s+na)\b", true),
        C("resolved", @"\bresolved\b", true), C("passed", @"\bpassed\b", true), C("failed", @"\bfailed\b"), C("tapos na", @"\b(?:(?:na)?tapos|nagawa)\s+na\b", true), C("subok na", @"\bsubok na\b"),
        C("granted", @"\bgranted\b"), C("authorized", @"\b(?:authorized|awtorisado(?:ng)?)\b", true), C("accepted", @"\baccepted\b"), C("denied", @"\bdenied\b"), C("closed", @"\bclosed\b"),
        C("shipped", @"\bshipped\b"), C("scheduled", @"\bscheduled\b"), C("diagnosed", @"\bdiagnosed\b"), C("verified", @"\b(?:verified|beripikado(?:ng)?|naberipika|na-?verify|napatunayan(?:g)?)\b", true), C("found", @"\bfound\b"),
        C("determined", @"\bdetermined\b"), C("identified", @"\b(?:identified|natukoy)\b", true),
    ];

    // A rewrite may repeat these only as often as the source does: diagnoses, outcomes, approvals, recommendations and causes.
    public static readonly Cue[] Forbidden =
    [
        C("confirmed", @"\b(?:confirmed|kumpirmado(?:ng)?|nakumpirma|kinumpirma|na-?confirm)\b", true), C("defective", @"\bdefective\b"), C("caused by", @"\bcaused by\b"), C("root cause", @"\broot cause\b"),
        C("warranty approved", @"\bwarranty approved\b"), C("approved", @"\b(?:approved|aprubado(?:ng)?|inaprubahan|naaprubahan|pinahintulutan)\b", true), C("passed", @"\bpassed\b", true), C("released", @"\breleased\b"),
        C("replaced", @"\breplaced\b"), C("replace", @"\breplace\b", true), C("fixed", @"\b(?:fixed|repaired|naayos|nakumpuni|naikumpuni|nalutas|na-?repair|na-?fix|ayos\s+na)\b", true), C("resolved", @"\bresolved\b", true), C("recommend", @"\brecommend(?:s|ed|ation)?\b"),
        C("should replace", @"\bshould replace\b"), C("kailangang palitan", @"\bkailangang palitan\b"), C("na-approve", @"\bna-?approve\b", true),
        C("diagnosed", @"\bdiagnosed\b"), C("verified", @"\b(?:verified|beripikado(?:ng)?|naberipika|na-?verify|napatunayan(?:g)?)\b", true), C("found", @"\bfound\b"), C("determined", @"\bdetermined\b"), C("identified", @"\b(?:identified|natukoy)\b", true),
        C("granted", @"\bgranted\b"), C("authorized", @"\b(?:authorized|awtorisado(?:ng)?)\b", true), C("accepted", @"\baccepted\b"), C("shipped", @"\bshipped\b"),
        C("cause", @"\bcaus(?:e|es|ed|ing)\b"), C("due to", @"\bdue to\b"), C("because", @"\bbecause\b"), C("result", @"\bresult(?:s|ed|ing)? (?:in|from)\b"),
        C("led to", @"\b(?:led|leads|leading) to\b"), C("therefore", @"\b(?:therefore|thus|hence)\b"), C("dahil", @"\bdahil\b"), C("sanhi", @"\b(?:sanhi|dahilan)\b"),
    ];

    // Narrow, morphology-aware semantic action/state cues protecting critical distinctions across EN/FIL/Taglish:
    // delete vs create, modify vs preserve, backup vs restore vs recovery, attempted vs completed replacement,
    // workaround vs permanent repair, boot vs complete verification, not reproduced vs repaired, not checked vs no fault found.
    public static readonly Cue[] ActionStates =
    [
        C("delete", @"\b(?:binu(?:bu)?ra|nabu(?:bu)?ra|nag(?:bu)?bura|mag(?:bu)?bura|bu(?:bu)?rahin|ibura|pag(?:bu)?bura)(?:ng)?\b|\b(?:(?:na|nag|mag|i|pag)-?)?delet(?:e[ds]?|ing|ion)\b|\bdinelete\b|\b(?:(?:na|nag|mag|i|pag)-?)?eras(?:e[ds]?|ing|ure)\b|\b(?:(?:na|nag|mag|i|pag)-?)?wip(?:e[ds]?|ing)\b"),
        C("create", @"\b(?:binu(?:bu)?o|nabu(?:bu)?o|bumu(?:bu)?o|bubu(?:o|uin)|buuin|nag(?:bu)?buo|mag(?:bu)?buo|pag(?:bu)?buo)(?:ng)?\b|\b(?:(?:na|nag|mag|i|pag)-?)?creat(?:e[ds]?|ing|ion)\b|\b(?:(?:na|nag|mag|i|pag)-?)?generat(?:e[ds]?|ing|ion)\b|\b(?:ginawa(?:ng)?|gumawa(?:\s+ng)?)\s+(?:mga\s+)?files?\b"),
        C("modify", @"\b(?:bin(?:a|aba)go|nab(?:a|aba)go|nag(?:ba)?bago|mag(?:ba)?bago|ba(?:ba)?guhin|pag(?:ba)?bago)(?:ng)?\b|\b(?:(?:na|nag|mag|i|pag)-?)?modif(?:y|ies|ied|ying|ication)\b|\b(?:(?:na|nag|mag|i|pag)-?)?alter(?:s|ed|ing|ation)?\b|\b(?:(?:na|nag|mag|i|pag)-?)?overwrit(?:e[ns]?|ing|ten)\b"),
        C("preserve", @"\b(?:(?:na|nag|mag|i|pag)-?)?preserv(?:e[ds]?|ing|ation)\b|\bintact\b|\buntouched\b|\bligtas\b|\bwalang\s+galaw\b|" + Hindi + @"\s+(?:nagalaw|ginalaw)\b"),
        C("backup", @"\b(?:(?:na|nag|mag|i|pag|naka)-?)?back(?:ed|ing)?[- ]?ups?\b|\b(?:(?:na|nag|mag|i|pag|naka)-?)?back(?:ed|ing)\s+up\b|\b(?:(?:na|nag|mag|i|pag|naka)-?)?backup(?:s|ped|ping)?\b"),
        C("restore", @"\b(?:(?:na|nag|mag|i|pag|naka)-?)?restor(?:e[ds]?|ing|ation)\b|\b(?:ibinalik|naibalik|ibalik|pagbabalik)\s+(?:ang\s+|ng\s+)?(?:mga\s+)?(?:files?|data|backup|system|image|os)\b"),
        C("recovery", @"\b(?:(?:na|nag|mag|i|pag|naka)-?)?recover(?:s|ed|ing|y)?\b|\b(?:(?:na|nag|mag|i|pag)-?)?retriev(?:e[ds]?|ing|al)\b"),
        C("attempt", @"\b(?:attempted|attempting|tried|trying\s+to|(?:nag|na|mag)-?attempt(?:ed|ing)?|(?:nag|na)-?try|sinubukan(?:g)?|sinusubukan(?:g)?|tinangka(?:ng)?|tinatangka(?:ng)?)\b|\battempts?\s+to\b|\b(?:replacement|repair|fix)\s+attempts?\b"),
        C("replaced_done", @"\b(?:pinalitan|napalitan|nagpalit|na-?replace(?:d)?|nag-?replace)\b", true),
        C("workaround", @"\b(?:workaround|temporary|temporarily|interim|stopgap|band-?aid|provisional|pansamantala(?:ng)?|panandalian(?:g)?|pampalit\s+muna|(?:nag|i)kabit\s+muna)\b"),
        C("permanent_repair", @"\b(?:permanent(?:ly)?\s+(?:repair(?:ed)?|fix(?:ed)?|solution|resolution|remedy)|permanente(?:ng)?\s+(?:ayos|naayos|pag-?aayos|pagkumpuni|solusyon|lunas)|permanently\s+(?:resolved|repaired|fixed)|tuluyang\s+(?:naayos|nakumpuni|nalutas))\b", true),
        C("full_verification", @"\b(?:fully\s+(?:verified|tested|checked|working|operational|functional)|complete(?:ly)?\s+(?:verified|verification|tested|checked|operational)|all\s+(?:tests?|checks?)\s+(?:passed|completed|done|ok)|ready\s+for\s+(?:release|deployment|production|use)|kumpleto(?:ng)?\s+(?:pagsusuri|beripikasyon|test(?:ing)?)|ganap\s+na(?:ng)?\s+(?:nasuri|beripikado|gumagana)|handa\s+na(?:ng)?\s+(?:gamitin|i-?release|ibalik))\b", true),
        C("not_reproduced", @"\b(?:not|never|unable\s+to|could\s+not|can\s+not|did\s+not|failed\s+to)\s+(?:(?:yet\s+)?(?:been\s+|be\s+)|yet\s+)?(?:reproduc(?:e[ds]?|ible)|replicat(?:e[ds]?)|recur(?:red)?)\b|\bno\s+repro(?:duction)?\b|" + Hindi + EncliticNoPa + @"\s+(?:pa\s+)?(?:(?:na|ma)-?reproduc(?:e[ds]?)|(?:na|ma)-?replicat(?:e[ds]?)|(?:na|ma)ulit|reproduc(?:e[ds]?)|replicat(?:e[ds]?))\b|" + Hindi + @"\s+(?:na\s+)?(?:lumabas|lumitaw)\s+(?:ang\s+)?(?:sira|isyu|problema|sintomas|error)\b"),
        C("not_checked", @"\b(?:not|never)\s+(?:yet\s+)?(?:been\s+)?(?:checked|tested|inspected|verified|examined|assessed|evaluated)(?:\s+yet)?\b|\b(?:did|do|does)\s+not\s+(?:check|test|inspect|verify|examine|assess|evaluate)\b|\b(?:unchecked|uninspected|unverified|unexamined)\b|" + Hindi + @"(?:\s+(?:ito|iyan|iyon|naman|rin|din|muna)){0,2}(?:\s+pa)?(?:\s+(?:ito|iyan|iyon|naman|rin|din|muna)){0,2}\s+(?:na-?check(?:ed)?|checked|na-?test(?:ed)?|tested|nasuri|sinuri|sinusuri|nasubukan|na-?inspect|naberipika|beripikado|nag-?check|nag-?test|nag-?inspect|nag-?verify|nagsuri|sumuri)\b"),
        C("no_fault_found", @"\bno\s+(?:fault|defect|issue|problem|error|trouble|damage)s?\s+(?:was\s+|were\s+)?(?:found|detected|observed|seen)\b|\bno\s+(?:fault|trouble)\s+found\b|\bno\s+(?:fault|defect)s?\b|\bfault[- ]?free\b|\bntf\b|\bwalang\s+(?:nakitang\s+|natagpuang\s+)?(?:sira|depekto|problema|isyu|pinsala|error)\b|\bwalang\s+(?:sira|depekto)\s+(?:na\s+)?(?:nakita|natagpuan)\b"),
    ];

    // Pairs where adding one side is a different claim. "on"/"off" are everyday prepositions, so they only count when the opposite is in the source.
    public static readonly (string[] A, string[] B, bool Common)[] Antonyms =
    [
        (["works"], ["fails"], false), (["able"], ["unable"], false), (["known"], ["unknown"], false), (["on"], ["off"], true), (["open"], ["closed"], false),
        (["pass"], ["fail"], false), (["noisy"], ["silent"], false), (["working"], ["faulty"], false), (["good"], ["bad"], false), (["replaced"], ["original"], false),
    ];

    private static readonly Dictionary<string, string> Numbers = new(StringComparer.OrdinalIgnoreCase)
    {
        ["two"] = "2",
        ["dalawa"] = "2",
        ["dalawang"] = "2",
        ["three"] = "3",
        ["tatlo"] = "3",
        ["tatlong"] = "3",
        ["four"] = "4",
        ["apat"] = "4",
        ["five"] = "5",
        ["lima"] = "5",
        ["limang"] = "5",
        ["six"] = "6",
        ["anim"] = "6",
        ["seven"] = "7",
        ["pito"] = "7",
        ["eight"] = "8",
        ["walo"] = "8",
        ["nine"] = "9",
        ["siyam"] = "9",
        ["ten"] = "10",
        ["sampu"] = "10",
        ["eleven"] = "11",
        ["twelve"] = "12",
        ["thirteen"] = "13",
        ["fourteen"] = "14",
        ["fifteen"] = "15",
        ["sixteen"] = "16",
        ["seventeen"] = "17",
        ["eighteen"] = "18",
        ["nineteen"] = "19",
        ["twenty"] = "20",
        ["thirty"] = "30",
        ["forty"] = "40",
        ["fifty"] = "50",
        ["sixty"] = "60",
        ["seventy"] = "70",
        ["eighty"] = "80",
        ["ninety"] = "90",
        ["hundred"] = "100",
        ["thousand"] = "1000",
        ["first"] = "1st",
        ["second"] = "2nd",
        ["third"] = "3rd",
        ["fourth"] = "4th",
        ["fifth"] = "5th",
        ["sixth"] = "6th",
        ["seventh"] = "7th",
        ["eighth"] = "8th",
        ["ninth"] = "9th",
        ["tenth"] = "10th",
        ["twice"] = "2",
        ["thrice"] = "3",
    };
    public static readonly Regex NumberWord = R(@"\b(?:" + string.Join("|", Numbers.Keys) + @")\b");
    public static string NumberKey(string word) => Numbers[word];
    // Number words are compared exactly as quantities, so they are not "content" for the novelty ratio.
    public static bool IsNumberWord(string word) => Numbers.ContainsKey(word);

    // Case-sensitive symbols (mV is not MV); the word units and byte/bps casing variants are normalized when building Quantities/Units.
    public static readonly Regex SymbolUnit = new(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)\s*(°\s?[CF]|%|[kKmMGT]?(?:V|A|W|Hz)|[kKMGT]B|[kmgt]b|[kKMGT]bps|[kmgt]bps|ms|mm|cm|km|kg|mg|rpm|dpi|s|m|g)(?![\p{L}\p{N}])", RegexOptions.CultureInvariant);
    private const string UnitWords = "volts?|amps?|watts?|ohms?|minutes?|mins?|seconds?|secs?|hours?|hrs?|days?|weeks?|months?|years?|units?|pcs|pieces?|percent|inch(?:es)?|(?:kilo|mega|giga|tera)bytes?|minuto|oras|araw|linggo|buwan|taon|piraso";
    public static readonly Regex WordUnit = R(@"(?<![\p{L}\p{N}\-./:])(\d+(?:[.,]\d+)?)\s*(" + UnitWords + @")(?![\p{L}\p{N}])");
    private static readonly string BareUnitWords = UnitWords.Replace("|minutes?|mins?|seconds?|secs?|hours?|hrs?|days?|weeks?|months?|years?|units?|pcs|pieces?", "");
    // A unit written without its number still counts, so Mbps cannot become Gbps and megabytes cannot become gigabytes.
    public static readonly Regex UnitToken = new(
        @"(?<![\p{L}])(?:°\s?[CF]|%)(?![\p{L}\p{N}])" +
        @"|(?<![\p{L}\p{N}-])(?:[kKMGT]B|[kmgt]b|[kKMGT]bps|[kmgt]bps|mV|kV|MV|mA|kA|mW|kW|MW|[kMG]Hz|Hz|ms|mm|cm|km|kg|mg|rpm|dpi|V|W)(?![\p{L}\p{N}-])" +
        @"|(?<=(?:\d|\bin|\bper)\s*)A(?![\p{L}\p{N}-])" +
        @"|(?<![\p{L}\p{N}])(?i:" + BareUnitWords + @")(?![\p{L}\p{N}])",
        RegexOptions.CultureInvariant);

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

    public static readonly Regex Role = R(@"\b(technician|customer|requester|supplier|staff|user|admin(?:istrator)?|vendor|client|manager|supervisor|tekniko|kliyente|humihiling)s?\b");
    // A move is from/to something: swapping them swaps the direction.
    public static readonly HashSet<string> Directional = new(StringComparer.Ordinal) { "from", "to", "into", "onto", "by", "with", "via" };

    // Function words only. Words that are both ("at", "may", "no") are left out of the language counts.
    public static readonly HashSet<string> Filipino = new(StringComparer.Ordinal)
    {
        "ang", "ng", "sa", "na", "pa", "ay", "mga", "ito", "nito", "para", "rin", "din", "ko", "mo", "namin", "natin", "niya", "nila", "kay", "kaya", "ngunit",
        "pero", "dahil", "kung", "ba", "lang", "naman", "noong", "bawat", "isa", "yung", "iyon", "dito", "doon", "mula", "hanggang", "habang", "pagkatapos",
        "bago", "hindi", "di", "wala", "walang", "ayaw", "yan", "po", "niyang", "nang", "sila", "kami", "tayo", "siya",
        "kahit", "pag", "muna", "upang", "subalit", "kapag", "lamang",
    };
    public static readonly HashSet<string> English = new(StringComparer.Ordinal)
    {
        "the", "a", "an", "is", "are", "was", "were", "be", "been", "has", "have", "had", "of", "to", "in", "on", "for", "with", "by", "from", "as", "it", "its",
        "this", "that", "these", "those", "and", "or", "but", "did", "does", "do", "not", "no", "after", "before", "during", "while", "each", "which", "there",
        "their", "his", "her", "if", "than", "then", "when", "will", "would", "can", "could", "should", "must", "shall", "being", "also", "only",
    };
    // Filler a tidy rewrite adds freely (plus split Filipino verbal prefixes); with the two lists above these are not "content" for the novelty ratio.
    public static readonly HashSet<string> Filler = new(StringComparer.Ordinal) { "remains", "remain", "remained", "still", "yet", "any", "all", "one", "who", "what", "how", "times", "time", "nag", "mag", "naka" };

    // Narrow, audited plain workplace editorial vocabulary (English and Filipino) excluded ONLY from novelty counting.
    // Still counted in dropped_content if present in source, and still checked by Forbidden, Status, Antonyms, Negation, Uncertainty, and Modality.
    // Zero ITSM/ITIL/SLA/CMDB jargon and zero diagnostic, causal, completion, status, or approval terms.
    public static readonly HashSet<string> NeutralEditorial = new(StringComparer.Ordinal)
    {
        // Plain English workplace editorial words
        "action", "actions", "although", "basic", "check", "checks", "component", "components",
        "condition", "current", "currently", "detail", "details", "device", "devices", "equipment", "existing", "experiencing",
        "following", "further", "having", "however", "initial", "instead", "issue", "issues", "item", "items",
        "note", "notes", "observation", "observations", "part", "parts", "problem", "problems", "regarding", "remaining",
        "report", "showing", "shows", "summary", "symptom", "symptoms", "technical", "though", "unit", "work",
        // Plain Filipino workplace editorial words
        "aksyon", "bahagi", "detalye", "gamit", "gayunpaman", "hinggil", "isyu", "kagamitan", "kalagayan", "karagdagan",
        "karagdagang", "kasalukuyan", "kasalukuyang", "kondisyon", "muli", "natitirang", "obserbasyon", "pagsuri", "pagsusuri",
        "pagsubok", "paunang", "piyesa", "problema", "samantala", "sintomas", "tala", "trabaho", "tungkol", "ulat", "yunit",
    };
}
