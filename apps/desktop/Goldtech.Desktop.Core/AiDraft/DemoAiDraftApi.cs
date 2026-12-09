using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// DEMO / TEST ONLY, used solely with the explicit <c>--demo</c> flag. It is not a model and not evidence of backend integration.
/// The "suggestion" is a deterministic clean-up of the input: whitespace collapsed, sentences capitalised and terminated.
/// It never adds words, so it cannot invent a diagnosis, cause, test result or part. Like the real endpoint it echoes the source
/// text and version it was given. Test hooks inject failures and slow responses.
/// </summary>
public sealed partial class DemoAiDraftApi : IAiDraftApi
{
    /// <summary>Demo rule only: inputs with fewer words than this get <see cref="AiDraftStatus.NeedsClarification"/>.</summary>
    public const int MinimumWords = 3;

    /// <summary>Number of requests received (including failed ones).</summary>
    public int CallCount { get; private set; }

    /// <summary>One-shot failure (timeout, unavailable, unauthorized, too long ...).</summary>
    public ApiError? NextError { get; set; }

    /// <summary>One-shot server warnings to return with the next suggestion.</summary>
    public IReadOnlyList<string>? NextWarnings { get; set; }

    /// <summary>One-shot <c>needs_clarification</c> regardless of input.</summary>
    public bool NextNeedsClarification { get; set; }

    /// <summary>Holds the next response until completed, to simulate a slow server. Cancellation is honoured while waiting.</summary>
    public Task? Gate { get; set; }

    /// <summary>
    /// TEST ONLY: replaces the deterministic clean-up to simulate a misbehaving model (for example one that drops a negation),
    /// so the fact-preservation aid can be exercised. Never set by the composition root.
    /// </summary>
    public Func<string, string>? Rewrite { get; set; }

    public async Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        CallCount++;
        var gate = Gate;
        var error = NextError;
        var warnings = NextWarnings ?? [];
        var clarify = NextNeedsClarification;
        NextError = null;
        NextWarnings = null;
        NextNeedsClarification = false;

        if (gate is not null)
        {
            await gate.WaitAsync(ct).ConfigureAwait(true);
        }

        ct.ThrowIfCancellationRequested();
        if (error is not null)
        {
            return ApiResult<AiDraftResult>.Fail(error);
        }

        if (clarify || WordCount(request.SourceText) < MinimumWords)
        {
            return ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.NeedsClarification, null, warnings, true, request.SourceText, request.SourceVersion));
        }

        var suggestion = Rewrite is { } rewrite ? rewrite(request.SourceText) : Tidy(request.SourceText);
        return ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, suggestion, warnings, true, request.SourceText, request.SourceVersion));
    }

    /// <summary>The demo runs in this process, so nothing leaves the computer.</summary>
    public Task<ApiResult<AiProcessing>> GetCapabilityAsync(CancellationToken ct) =>
        Task.FromResult(ApiResult<AiProcessing>.Ok(new AiProcessing(true, External: false, ConsentRequired: false)));

    /// <summary>Deterministic, word-preserving clean-up. Identifier-like first words are left in their original case.</summary>
    public static string Tidy(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var collapsed = Whitespace().Replace(text.Trim(), " ");
        if (collapsed.Length == 0)
        {
            return collapsed;
        }

        var builder = new StringBuilder(collapsed.Length + 1);
        var startOfSentence = true;
        for (var i = 0; i < collapsed.Length; i++)
        {
            var c = collapsed[i];
            if (startOfSentence && char.IsLetter(c) && IsPlainWordAt(collapsed, i))
            {
                builder.Append(char.ToUpper(c, CultureInfo.InvariantCulture));
                startOfSentence = false;
                continue;
            }

            if (!char.IsWhiteSpace(c))
            {
                startOfSentence = false;
            }

            builder.Append(c);
            if (c is '.' or '!' or '?' && (i + 1 == collapsed.Length || collapsed[i + 1] == ' '))
            {
                startOfSentence = true;
            }
        }

        if (builder[^1] is not ('.' or '!' or '?'))
        {
            builder.Append('.');
        }

        return builder.ToString();
    }

    private static bool IsPlainWordAt(string text, int start)
    {
        var end = start;
        while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] is not ('.' or ',' or ';' or ':' or '!' or '?'))
        {
            if (!char.IsLetter(text[end]) && text[end] is not ('\'' or '’'))
            {
                return false;
            }

            end++;
        }

        return true;
    }

    private static int WordCount(string text) => Whitespace().Split(text.Trim()).Count(w => w.Length > 0);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
