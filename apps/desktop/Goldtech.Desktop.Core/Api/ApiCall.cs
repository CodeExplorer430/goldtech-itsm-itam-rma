using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Goldtech.Desktop.Core.Api;

/// <summary>Shared request execution and error mapping. Response bodies are parsed for the stable error code only.</summary>
internal static class ApiCall
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
    };

    // Missing or null required members make the body malformed (invalid_response) instead of surfacing as null references.
    private static readonly JsonSerializerOptions Strict = new(Json)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static async Task<ApiResult<T>> SendAsync<T>(
        HttpClient http,
        HttpRequestMessage request,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read,
        CancellationToken ct)
    {
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return ApiResult<T>.Ok(await read(response, ct).ConfigureAwait(false));
            }

            return ApiResult<T>.Fail(await MapErrorAsync(response, ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ApiResult<T>.Fail(new ApiError(ApiErrorKind.Timeout));
        }
        catch (StaleSessionException)
        {
            return ApiResult<T>.Fail(new ApiError(ApiErrorKind.StaleSession));
        }
        catch (HttpRequestException)
        {
            return ApiResult<T>.Fail(new ApiError(ApiErrorKind.Network));
        }
        catch (JsonException)
        {
            return ApiResult<T>.Fail(new ApiError(ApiErrorKind.Server, Code: "invalid_response"));
        }
    }

    public static Task<T> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct) => ReadAsync<T>(response, Json, ct);

    /// <summary>Reads a body whose every constructor member must be present, and non-null unless declared nullable.</summary>
    public static Task<T> ReadStrictAsync<T>(HttpResponseMessage response, CancellationToken ct) => ReadAsync<T>(response, Strict, ct);

    /// <summary>The nullability rules above do not reach list elements, so a <c>[null]</c> is rejected here.</summary>
    public static List<T> NoNulls<T>(List<T> items) =>
        items.Exists(i => i is null) ? throw new JsonException("null list entry") : items;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, JsonSerializerOptions options, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(options, ct).ConfigureAwait(false) ?? throw new JsonException("empty body");
        }
        catch (InvalidOperationException e)
        {
            throw new JsonException("unreadable body", e); // for example a charset the runtime does not know
        }
    }

    private static async Task<ApiError> MapErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var correlation = response.Headers.TryGetValues("X-Correlation-ID", out var values) ? values.FirstOrDefault() : null;
        string? code = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), cancellationToken: ct).ConfigureAwait(false);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                code = doc.RootElement.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                correlation ??= doc.RootElement.TryGetProperty("correlationId", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
            }
        }
        catch (JsonException)
        {
            // non-JSON error body (proxy, etc.): status code alone decides
        }

        if (correlation is not null && !System.Text.RegularExpressions.Regex.IsMatch(correlation, @"^[\w:.-]{1,64}$"))
        {
            correlation = null; // shown to the user as a support reference: never echo anything that is not a short plain token
        }

        var kind = (int)response.StatusCode switch
        {
            401 => ApiErrorKind.Unauthorized,
            403 => ApiErrorKind.Forbidden,
            404 => ApiErrorKind.NotFound,
            409 => ApiErrorKind.Rejected,
            412 => ApiErrorKind.StaleVersion,
            400 or 422 => ApiErrorKind.Validation,
            429 => ApiErrorKind.RateLimited,
            _ => ApiErrorKind.Server,
        };
        // 428 means the client forgot If-Match: a defect, reported as a server-class error with its code.
        return new ApiError(kind, correlation, code ?? $"http_{(int)response.StatusCode}");
    }

    public static HttpRequestMessage Post(string path, object? body, string? etag, string? idempotencyKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body ?? new { }, options: Json) };
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        return request;
    }

    public static string? ETagOf(HttpResponseMessage response) => response.Headers.ETag?.ToString();

    public static bool IsNoContent(HttpResponseMessage response) => response.StatusCode == HttpStatusCode.NoContent;
}
