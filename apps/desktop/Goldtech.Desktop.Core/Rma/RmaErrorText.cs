using System.Text.RegularExpressions;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Safe, RMA-worded messages for <see cref="ApiError"/>. Shows only fixed text, the server's machine code (when it is a plain
/// identifier) and the correlation id: never record content, product data or tokens.
/// </summary>
public static partial class RmaErrorText
{
    public static string For(ApiError error)
    {
        var text = error.Kind switch
        {
            ApiErrorKind.StaleVersion => "The service case was changed by someone else. Reload the latest version; your input is kept.",
            ApiErrorKind.Forbidden => "You do not have permission to edit this service case. The assessment is shown read-only.",
            ApiErrorKind.NotFound => "The service case was not found or is no longer accessible.",
            ApiErrorKind.Validation => "The server rejected the input. Check the required fields and the notes length.",
            ApiErrorKind.Rejected => RejectedText(error.Code),
            _ => null,
        };

        if (text is null)
        {
            return error.UserMessage; // shared wording for session, network, timeout, rate limit and server errors
        }

        return error.CorrelationId is null ? text : $"{text} (ref {error.CorrelationId})";
    }

    private static string RejectedText(string? code) => code switch
    {
        "evaluation_completed" => "The technical evaluation is already completed; the record is read-only.",
        "assessment_incomplete" => "The server requires findings, a diagnosis and a recommended disposition before completion.",
        "invalid_transition" => "That action is not allowed in the service case's current stage.",
        "idempotency_conflict" => "This request key was already used for different content. Review and submit again.",
        _ when code is not null && SafeCode().IsMatch(code) => $"The server rejected this action (code {code}).",
        _ => "The server rejected this action because of the service case's current stage.",
    };

    [GeneratedRegex("^[a-z0-9_]{1,64}$")]
    private static partial Regex SafeCode();
}
