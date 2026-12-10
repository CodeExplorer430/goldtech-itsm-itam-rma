using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// AI-specific user messages. They never contain the user's text, model names, hosts or ports; only a correlation reference.
/// Every message says the manual path still works, because AI failure must never block documentation. Wording comes from the
/// stable status and code only, never from a server-supplied title or detail.
/// </summary>
public static class AiDraftMessages
{
    public const string ManualStillWorks = "Your text is unchanged; you can keep editing and save it manually.";

    public const string Cancelled = "AI suggestion cancelled. " + ManualStillWorks;

    public const string NeedsClarification = "The assistant needs more detail and returned no suggestion. Add the missing facts yourself, or save your text as written.";

    /// <summary>The ticket changed since the editor read it (412 stale_source_version). The editor never retries silently.</summary>
    public const string TicketChanged = "The ticket changed since you opened it. Reload the ticket, then request a suggestion again. " + ManualStillWorks;

    public const string TicketReloaded = "The ticket was reloaded. Request a suggestion again for the latest version. " + ManualStillWorks;

    public const string SaveBusy = "Another save is in progress. Wait for it to finish, then accept again. Your text is kept.";

    public const string DestinationLocal = "Where your text goes: the AI service run for the Goldtech server. It is not sent to an external provider.";

    public const string DestinationExternal = "Where your text goes: an external AI service outside Goldtech. Use synthetic text only.";

    public const string DestinationUnknown = "Where your text goes: the server has not confirmed it, so treat it as an external AI service.";

    public const string DestinationDemo = "Demo: your text stays on this computer.";

    public const string TurnedOff = "AI suggestions are turned off or not set up on the server. You can edit and save your text yourself.";

    public static string TooLong => $"The text is longer than the {AiDraftLimits.MaxSourceLength} characters the assistant accepts, so nothing was sent. {ManualStillWorks}";

    public static string For(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error.Kind == ApiErrorKind.StaleVersion)
        {
            return WithReference(TicketChanged, error);
        }

        var text = error switch
        {
            { Kind: ApiErrorKind.Timeout } or { Code: "ai_timeout" } => "The AI suggestion timed out.",
            { Kind: ApiErrorKind.Unauthorized } => "AI suggestions need a valid session. Sign in again to use them.",
            { Code: "ai_consent_required" } => "The server needs your consent to send this text to an external AI service. Tick the consent box, then ask again.",
            { Kind: ApiErrorKind.Forbidden } => "You are not permitted to request AI suggestions for this record.",
            { Kind: ApiErrorKind.NotFound } => "The ticket is not accessible for AI suggestions. Only the assigned technician can request them.",
            { Code: "input_too_long" or "output_too_long" or "ai_context_too_large" } => "The text is too long for the assistant.",
            { Kind: ApiErrorKind.Validation, Code: "task_not_supported" } => "This kind of suggestion is not available in the workbench.",
            { Kind: ApiErrorKind.Validation } => "The assistant rejected the request. The text must not be blank or longer than the limit.",
            { Kind: ApiErrorKind.RateLimited } => "The assistant is busy. Wait a moment before asking again.",
            { Code: "ai_invalid_output" } => "The assistant returned an answer the server could not use.",
            { Code: "ai_disabled" } => "AI suggestions are turned off on the server.",
            { Code: "ai_circuit_open" } => "AI suggestions are paused after repeated failures. Try again later.",
            { Code: "source_version_required" } => "The request was missing the ticket version. Reload the ticket, then request again.",
            _ => "The AI assistant is unavailable right now.",
        };
        return WithReference($"{text} {ManualStillWorks}", error);
    }

    /// <summary>Message for a failed accept: the record's own save error, except for the editor-level busy case.</summary>
    public static string ForSave(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Code == "busy" ? SaveBusy : error.UserMessage;
    }

    /// <summary>
    /// Fixed wording for the server's documented warning codes. An unknown value is shown as the server sent it (plain text),
    /// because hiding a warning is worse than showing an unfamiliar one.
    /// </summary>
    public static string Warning(string code) => code switch
    {
        "fidelity_review_required" => "The AI suggestion was not accepted because it may have changed facts or wording the checker protects. Your original text is unchanged.",
        "remove_sensitive_input" => "Your text looks like it contains a password, key or token. Remove it before asking again.",
        "instruction_like_source" => "Your text contains wording that looks like instructions to the assistant. Rephrase it as a plain note before asking again.",
        _ => code.Length <= MaxUnknownWarning ? code : code[..MaxUnknownWarning] + "…",
    };

    private const int MaxUnknownWarning = 200;

    public const string Unqualified = "The model is experimental and not qualified; check every statement.";

    public const string Qualified = "The model passed the documented qualification, but every statement must still be checked.";

    public const string BoundedPolicy = "The AI may reword, shorten or reorder the text. Check every fact.";

    /// <summary>
    /// Notice under a suggestion. Only the exact word "qualified" says the model passed; any other word the server sends is treated
    /// as unqualified, and no word at all (an older server) makes no claim. Only the exact "bounded-v4" states the policy.
    /// </summary>
    public static string? Processing(bool? external, string? qualification, string? editPolicy)
    {
        var parts = new[]
        {
            external switch
            {
                true => "This answer was processed by an external AI service.",
                false => "This answer was processed by the local AI service.",
                _ => null,
            },
            qualification switch
            {
                null => null,
                "qualified" => Qualified,
                _ => Unqualified,
            },
            editPolicy == "bounded-v4" ? BoundedPolicy : null,
        };
        var notice = string.Join(' ', parts.Where(p => p is not null));
        return notice.Length == 0 ? null : notice;
    }

    private static string WithReference(string text, ApiError error) =>
        error.CorrelationId is null ? text : $"{text} (ref {error.CorrelationId})";
}
