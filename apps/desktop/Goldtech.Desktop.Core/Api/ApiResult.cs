namespace Goldtech.Desktop.Core.Api;

public enum ApiErrorKind
{
    Unauthorized,
    Forbidden,
    NotFound,
    /// <summary>412: the ticket changed since it was read (stale ETag).</summary>
    StaleVersion,
    /// <summary>409: a business rule rejected the action (invalid transition, diagnosis required, idempotency mismatch).</summary>
    Rejected,
    Validation,
    RateLimited,
    Network,
    Timeout,
    Server,
}

/// <summary>Error from the API. Carries only a machine code and correlation id, never record content or tokens.</summary>
public sealed record ApiError(ApiErrorKind Kind, string? CorrelationId = null, string? Code = null)
{
    public string UserMessage
    {
        get
        {
            var text = Kind switch
            {
                ApiErrorKind.Unauthorized => "Your session has expired or the sign-in was rejected. Sign in again; unsaved input is kept.",
                ApiErrorKind.Forbidden => "You do not have permission for this action.",
                ApiErrorKind.NotFound => "The record was not found or is no longer accessible.",
                ApiErrorKind.StaleVersion => "The ticket was changed by someone else. Reload the latest version, then review your input.",
                ApiErrorKind.Rejected => RejectedMessage(),
                ApiErrorKind.Validation => "The server rejected the input. Check the fields and try again.",
                ApiErrorKind.RateLimited => "Too many attempts. Wait a moment and try again.",
                ApiErrorKind.Network => "The server cannot be reached. Check the connection and retry.",
                ApiErrorKind.Timeout => "The request timed out. Retry.",
                _ => "The server reported an error. Retry later.",
            };
            return CorrelationId is null ? text : $"{text} (ref {CorrelationId})";
        }
    }

    private string RejectedMessage() => Code switch
    {
        "diagnosis_required" => "Save a verified diagnosis for this work cycle before resolving.",
        "invalid_transition" => "That action is not allowed in the ticket's current state.",
        _ => "The server rejected this action because of the ticket's current state or a repeated request.",
    };
}

public sealed class ApiResult<T>
{
    private ApiResult(T? value, ApiError? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }

    public ApiError? Error { get; }

    public bool IsSuccess => Error is null;

    public static ApiResult<T> Ok(T value) => new(value, null);

    public static ApiResult<T> Fail(ApiError error) => new(default, error);
}
