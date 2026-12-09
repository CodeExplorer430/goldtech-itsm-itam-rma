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
            _ when error.Code == ApiError.OutcomeUnknownCode =>
                "No usable answer came from the server, so this may already have been saved. Retrying now, without reloading, will not apply it twice. "
                + "Reload the latest version to check what was saved. Your input is kept.",
            ApiErrorKind.StaleVersion => "The service case was changed by someone else. Reload the latest version; your input is kept.",
            ApiErrorKind.Forbidden => ForbiddenText(error.Code),
            ApiErrorKind.NotFound => "The service case was not found or is not assigned to you.",
            ApiErrorKind.Validation => ValidationText(error.Code),
            ApiErrorKind.Rejected => RejectedText(error.Code),
            ApiErrorKind.Server when error.Code == "precondition_required" => "The server did not receive the case version. Reload the case, then try again.",
            ApiErrorKind.Server when error.Code == "invalid_response" => "The server answered in an unexpected format. Nothing was changed on screen; retry later.",
            _ => null,
        };

        if (text is null)
        {
            return error.UserMessage; // shared wording for session, network, timeout, rate limit and server errors
        }

        return error.CorrelationId is null ? text : $"{text} (ref {error.CorrelationId})";
    }

    private static string ForbiddenText(string? code) => code switch
    {
        "assigned_technician_required" => "Only the technician assigned to this case can change the assessment. It is shown read-only.",
        "service_staff_required" or "supervisor_required" => "That action belongs to Web staff and is not available in this app.",
        _ => "You do not have permission for this service case. The assessment is shown read-only.",
    };

    private static string ValidationText(string? code) => code switch
    {
        "invalid_assessment" => "The server requires findings, a recommended disposition (at most 200 characters) and repair or diagnostic evidence, none blank.",
        "invalid_command" => "A text is longer than the server allows (findings and evidence 10000 characters, disposition 200).",
        "invalid_page" => "The server refused the page request. Refresh the list.",
        "idempotency_key_required" => "The request had no retry key. Try again.",
        _ => "The server rejected the input. Check the findings, disposition and evidence.",
    };

    private static string RejectedText(string? code) => code switch
    {
        "invalid_transition" => "That action is not allowed in the service case's current stage. Reload the case.",
        "assessment_required" => "The server requires saved findings, a disposition and evidence before the assessment can be completed.",
        "idempotency_mismatch" => "This request key was already used for different content. Review and submit again.",
        "conflict" => "The server reported a conflicting record. Reload the case, then try again.",
        _ when code is not null && SafeCode().IsMatch(code) => $"The server rejected this action (code {code}).",
        _ => "The server rejected this action because of the service case's current stage.",
    };

    [GeneratedRegex("^[a-z0-9_]{1,64}$")]
    private static partial Regex SafeCode();
}
