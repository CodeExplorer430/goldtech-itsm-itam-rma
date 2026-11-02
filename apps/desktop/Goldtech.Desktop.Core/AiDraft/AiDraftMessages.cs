using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// AI-specific user messages. They never contain the user's text, model names, hosts or ports; only a correlation reference.
/// Every message says the manual path still works, because AI failure must never block documentation.
/// </summary>
public static class AiDraftMessages
{
    public const string ManualStillWorks = "Your text is unchanged; you can keep editing and save it manually.";

    public const string Cancelled = "AI suggestion cancelled. " + ManualStillWorks;

    public const string NeedsClarification = "The assistant needs more detail and returned no suggestion. Add the missing facts yourself, or save your text as written.";

    public static string TooLong => $"The text is longer than the {AiDraftLimits.MaxSourceLength} characters the assistant accepts, so nothing was sent. {ManualStillWorks}";

    public static string For(ApiError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var text = error switch
        {
            { Kind: ApiErrorKind.Timeout } => "The AI suggestion timed out.",
            { Kind: ApiErrorKind.Unauthorized } => "AI suggestions need a valid session. Sign in again to use them.",
            { Kind: ApiErrorKind.Forbidden } => "You are not permitted to request AI suggestions for this record.",
            { Kind: ApiErrorKind.NotFound } => "The record is not accessible for AI suggestions.",
            { Kind: ApiErrorKind.Validation, Code: "input_too_long" or "output_too_long" } => "The text is too long for the assistant.",
            { Kind: ApiErrorKind.Validation } => "The assistant rejected the request.",
            { Kind: ApiErrorKind.RateLimited } => "The assistant is busy. Wait a moment before asking again.",
            _ => "The AI assistant is unavailable right now.",
        };
        var reference = error.CorrelationId is null ? string.Empty : $" (ref {error.CorrelationId})";
        return $"{text} {ManualStillWorks}{reference}";
    }
}
