using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

// PROPOSED (issue #10), not published. These shapes follow docs/ai/ai-documentation-assistant.md and SPEC-005; the backend
// has not published POST /api/v1/ai/document-drafts, so no HTTP adapter exists. Change them when the contract is published.

/// <summary>Drafting tasks the WPF workbench may request. <c>refine_ticket</c> is Web-only and deliberately absent.</summary>
public enum AiDraftTask
{
    /// <summary>Wire name <c>refine_worklog</c>: reword a technician note without adding facts.</summary>
    RefineWorklog,

    /// <summary>Wire name <c>draft_report_narrative</c>: narrative only; ids, dates, quantities, warranty and signatures stay locked.</summary>
    DraftReportNarrative,
}

public static class AiDraftTaskNames
{
    public static string WireName(this AiDraftTask task) => task switch
    {
        AiDraftTask.RefineWorklog => "refine_worklog",
        AiDraftTask.DraftReportNarrative => "draft_report_narrative",
        _ => throw new ArgumentOutOfRangeException(nameof(task)),
    };
}

/// <summary>PROPOSED request. The client sends only the task, the record id and the user's text; the backend loads permitted context.</summary>
public sealed record AiDraftRequest(AiDraftTask Task, Guid? RecordId, string SourceText, string? Language = null);

public enum AiDraftStatus
{
    /// <summary>A candidate wording for human review.</summary>
    Suggested,

    /// <summary>The input is insufficient; the server returns no suggestion text instead of guessing.</summary>
    NeedsClarification,
}

/// <summary>
/// PROPOSED response. <see cref="RequiresUserReview"/> is always true by contract. There is no confidence score, model name or
/// telemetry field on purpose: the client must not show or invent them.
/// </summary>
public sealed record AiDraftResult(AiDraftStatus Status, string? Suggestion, IReadOnlyList<string> Warnings, bool RequiresUserReview = true);

/// <summary>An application-owned value (id, date, quantity, warranty field, signature) the editor shows but can never change.</summary>
public sealed record LockedField(string Label, string Value);

/// <summary>What the host record hands to the editor. <see cref="OriginalText"/> is a snapshot the editor never mutates.</summary>
public sealed record AiDraftContext(AiDraftTask Task, Guid? RecordId, string OriginalText, IReadOnlyList<LockedField> LockedFields)
{
    public static AiDraftContext Worklog(Guid recordId, string originalText) => new(AiDraftTask.RefineWorklog, recordId, originalText, []);
}

public static class AiDraftLimits
{
    /// <summary>PROPOSED client-side bound (issue #10 asks the backend to publish the real one). Longer text is never sent.</summary>
    public const int MaxSourceLength = 4000;
}

/// <summary>Display hygiene for untrusted suggestion text. It stays plain text; nothing in it is parsed or executed.</summary>
public static class AiDraftText
{
    /// <summary>Removes control characters (except line breaks and tabs) and bidirectional overrides that could disguise text.</summary>
    public static string Sanitize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Concat(text.Where(c => c is '\n' or '\r' or '\t' || !(char.IsControl(c) || IsBidiControl(c))));
    }

    private static bool IsBidiControl(char c) => c is >= '‪' and <= '‮' or >= '⁦' and <= '⁩' or '‎' or '‏';
}

/// <summary>Adapts a record's normal authorized save command to the editor's accept delegate (null error = saved).</summary>
public static class AiDraftSave
{
    public static Func<string, CancellationToken, Task<ApiError?>> From<T>(Func<string, CancellationToken, Task<ApiResult<T>>> save)
    {
        ArgumentNullException.ThrowIfNull(save);
        return async (text, ct) => (await save(text, ct).ConfigureAwait(true)).Error;
    }
}
