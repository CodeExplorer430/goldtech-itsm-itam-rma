namespace Goldtech.Desktop.Core.Api;

public enum ApiErrorKind { Unauthorized, Forbidden, NotFound, Conflict, Validation, Network, Timeout, Server }

/// <summary>Error from the API. Carries only a correlation id, never record content or tokens (FR-012).</summary>
public sealed record ApiError(ApiErrorKind Kind, string? CorrelationId = null)
{
    public string UserMessage
    {
        get
        {
            var text = Kind switch
            {
                ApiErrorKind.Unauthorized => "Your session has expired. Sign in again; your unsaved input is kept.",
                ApiErrorKind.Forbidden => "You do not have permission for this action.",
                ApiErrorKind.NotFound => "The record was not found or is no longer accessible.",
                ApiErrorKind.Conflict => "The ticket was changed by someone else. Reload the latest version, then review your input.",
                ApiErrorKind.Validation => "The server rejected the input. Check the highlighted fields.",
                ApiErrorKind.Network => "The server cannot be reached. Check the connection and retry.",
                ApiErrorKind.Timeout => "The request timed out. Retry.",
                _ => "The server reported an error. Retry later.",
            };
            return CorrelationId is null ? text : $"{text} (ref {CorrelationId})";
        }
    }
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
