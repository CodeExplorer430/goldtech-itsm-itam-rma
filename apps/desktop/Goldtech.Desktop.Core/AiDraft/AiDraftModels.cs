using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

// Shapes of POST /api/v1/ai/document-drafts as published in the pinned contract (development candidate 383d2df, unmerged and
// unapproved). The HTTP adapter is HttpAiDraftApi; DemoAiDraftApi exists only for the explicit --demo flag.

/// <summary>Drafting tasks the WPF workbench may request. <c>refine_ticket</c> is Web-only and deliberately absent.</summary>
public enum AiDraftTask
{
    /// <summary>Wire name <c>refine_worklog</c>: reword a technician note without adding facts. The only task the real adapter sends.</summary>
    RefineWorklog,

    /// <summary>
    /// Wire name <c>draft_report_narrative</c>: narrative only; ids, dates, quantities, warranty and signatures stay locked.
    /// Not offered with the real adapter (the contract defines no accept target for an RMA narrative); demo and tests only.
    /// </summary>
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

/// <summary>Languages the contract accepts (<c>en</c>, <c>fil</c>, <c>taglish</c>). The default is English.</summary>
public static class AiDraftLanguages
{
    public const string Default = "en";

    public static readonly IReadOnlyList<AiDraftLanguage> All =
    [
        new("en", "English"),
        new("fil", "Filipino"),
        new("taglish", "Taglish"),
    ];

    public static bool IsKnown(string? code) => All.Any(l => l.Code == code);
}

public sealed record AiDraftLanguage(string Code, string Label);

/// <summary>
/// Draft request. The client sends the task, the ticket id, the ticket version it last read, the user's text and the language;
/// the backend loads permitted context and rejects a stale <see cref="SourceVersion"/> (412) or a missing one (428).
/// </summary>
public sealed record AiDraftRequest(
    AiDraftTask Task,
    Guid? RecordId,
    string SourceText,
    string? Language = null,
    long? SourceVersion = null,
    bool ExternalProcessingConsent = false,
    string RecordKind = "ticket");

/// <summary>The server's answer to "where would my text go", from <c>GET /api/v1/ai/capabilities</c>. No provider or model.</summary>
public sealed record AiProcessing(bool Enabled, bool External, bool ConsentRequired)
{
    /// <summary>Only an explicit answer on both counts lets text be sent without the user's consent.</summary>
    public bool StaysLocal => !External && !ConsentRequired;
}

public enum AiDraftStatus
{
    /// <summary>A candidate wording for human review.</summary>
    Suggested,

    /// <summary>The input is insufficient; the server returns no suggestion text instead of guessing.</summary>
    NeedsClarification,
}

/// <summary>
/// Draft response. <see cref="RequiresUserReview"/> is always true by contract. There is no confidence score, model name or
/// telemetry field on purpose: the client must not show or invent them. <see cref="External"/> (null when the server does not
/// say), <see cref="Qualification"/> and <see cref="EditPolicy"/> (both the server's words, null when absent) are the only parts of the server's provenance the client reads. <see cref="SourceText"/> and <see cref="SourceVersion"/>
/// are the server's echo of what it drafted from; the echoed text is what a later accept records as the draft's origin.
/// </summary>
public sealed record AiDraftResult(
    AiDraftStatus Status,
    string? Suggestion,
    IReadOnlyList<string> Warnings,
    bool RequiresUserReview = true,
    string? SourceText = null,
    long? SourceVersion = null,
    bool? External = null,
    string? Qualification = null,
    string? EditPolicy = null);

/// <summary>An application-owned value (id, date, quantity, warranty field, signature) the editor shows but can never change.</summary>
public sealed record LockedField(string Label, string Value);

/// <summary>
/// What the host record hands to the editor. <see cref="OriginalText"/> is a snapshot the editor never mutates.
/// <see cref="SourceVersion"/> is the record version the host last read; the host pushes newer versions with
/// <c>AiDraftEditorViewModel.UpdateSourceVersion</c> so a request always carries the version current at that moment.
/// </summary>
public sealed record AiDraftContext(AiDraftTask Task, Guid? RecordId, string OriginalText, IReadOnlyList<LockedField> LockedFields, long? SourceVersion = null)
{
    public static AiDraftContext Worklog(Guid recordId, string originalText, long? sourceVersion = null) =>
        new(AiDraftTask.RefineWorklog, recordId, originalText, [], sourceVersion);
}

public static class AiDraftLimits
{
    /// <summary>The server rejects blank source text and text longer than this with 400 <c>ai_invalid_input</c>; longer text is never sent.</summary>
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

/// <summary>
/// Adapts a record's normal authorized save command to the editor's accept delegate (null error = saved). The delegate gets the
/// text to save and the draft origin to record with it (null when the saved text is not an accepted AI draft).
/// </summary>
public static class AiDraftSave
{
    public static Func<string, DraftOrigin?, CancellationToken, Task<ApiError?>> From<T>(Func<string, DraftOrigin?, CancellationToken, Task<ApiResult<T>>> save)
    {
        ArgumentNullException.ThrowIfNull(save);
        return async (text, origin, ct) => (await save(text, origin, ct).ConfigureAwait(true)).Error;
    }
}
