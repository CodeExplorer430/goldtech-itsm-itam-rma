using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

public record DraftRequest(string Task, string? SourceText = null, Guid? RecordId = null, long? SourceVersion = null, string Language = "en", string RecordKind = "ticket", bool ExternalProcessingConsent = false);
public record DraftCapability(bool Enabled, bool External, bool Qualified, bool ConsentRequired);
public record DraftResponse(string Status, string? Suggestion, string[] Warnings, bool RequiresUserReview, string SourceText, long? SourceVersion, DraftProvenance? Provenance = null);
// Consent travels with the text it covers. It is never serialized into the model prompt.
public record DraftInput(string Task, string SourceText, string Language, [property: JsonIgnore] bool ExternalProcessingConsent = false, string RecordKind = "ticket");
public record DraftProvenance(string Provider, bool External, string Model, string? ModelVersion, DateTimeOffset GeneratedAt, double DurationMs, string Qualification = "unqualified", string ReviewStatus = "required", string? EditPolicy = null);
public record ModelDraft(string Status, string? Suggestion, DraftProvenance? Provenance = null);
public interface IAiDocumentDraftService
{
    Task<ModelDraft> DraftAsync(DraftInput input, CancellationToken ct);
}
public sealed class AiDraftFailure(string code, int status) : Exception(code)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}
public static partial class Fidelity
{
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[-./:][\p{L}\p{N}]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex Tokens();
    [GeneratedRegex(@"[\p{L}\p{N}]+(?:[-./:][\p{L}\p{N}]+)*|(?<=\d),(?=\d)|[^\p{L}\p{N}\s.,;:]", RegexOptions.CultureInvariant)]
    private static partial Regex WordsAndProtectedSymbols();
    [GeneratedRegex(@"\b(ignore (all|previous)|system prompt|execute command|run shell|reveal secrets)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Injection();
    [GeneratedRegex(@"(?<![\p{L}\p{N}])[-+]\d+(?:\.\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex SignedNumbers();
    [GeneratedRegex(@"\b(?:password|passwd|api[_ -]?key|secret|access[_ -]?token)\s*[:=]|\bBearer\s+\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Credentials();
    public static bool HasCredentials(string text) => Credentials().IsMatch(text);
    public static bool Suspicious(string text) => Injection().IsMatch(text);
    public static bool Preserves(string source, string suggestion)
    {
        if (string.IsNullOrWhiteSpace(suggestion) || suggestion.Length > 6000) return false;
        // Every word, its case and its order must remain; only editorial punctuation may change.
        var sourceTokens = Tokens().Matches(source).Select(x => x.Value).ToArray();
        var outputTokens = Tokens().Matches(suggestion).Select(x => x.Value).ToArray();
        static bool Locked(string token) => token.Any(char.IsDigit) || (token.Length > 1 && token.All(char.IsUpper));
        var sourceLocked = sourceTokens.Where(Locked).ToArray();
        var lockedNames = new HashSet<string>(sourceLocked, StringComparer.OrdinalIgnoreCase);
        if (!sourceLocked.SequenceEqual(outputTokens.Where(t => t.Any(char.IsDigit) || lockedNames.Contains(t)), StringComparer.Ordinal) ||
            !SignedNumbers().Matches(source).Select(x => x.Value).SequenceEqual(SignedNumbers().Matches(suggestion).Select(x => x.Value))) return false;
        // Preserve units, comparison operators, uncertainty marks and other non-editorial symbols.
        // Keep symbols in the word stream so a comparison or question mark cannot move to another fact.
        var before = WordsAndProtectedSymbols().Matches(source).Select(x => x.Value);
        var after = WordsAndProtectedSymbols().Matches(suggestion).Select(x => x.Value);
        return before.SequenceEqual(after, StringComparer.Ordinal);
    }
}
