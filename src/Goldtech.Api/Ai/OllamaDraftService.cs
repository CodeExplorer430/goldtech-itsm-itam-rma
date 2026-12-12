using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Goldtech.Api.Ai;

// The existing type name remains compatible with the pilot's adapter registration and tests.
public sealed partial class OllamaDraftService(HttpClient http, IConfiguration config, DraftProviderCircuit? circuit = null, IHostEnvironment? host = null, ILogger<OllamaDraftService>? log = null) : IAiDocumentDraftService
{
    private readonly DraftProviderCircuit breaker = circuit ?? new();

    [GeneratedRegex(@"\A(?:[0-9]+(?:\.[0-9]+)?(?:ms|s|m|h))+\z", RegexOptions.CultureInvariant)]
    private static partial Regex SafeDurationHeader();

    private static long? SafeHeaderLong(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) && long.TryParse(values.FirstOrDefault()?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed : null;

    private static string? SafeHeaderDuration(HttpResponseHeaders headers, string name)
    {
        if (!headers.TryGetValues(name, out var values)) return null;
        var raw = values.FirstOrDefault()?.Trim();
        return raw is { Length: > 0 and <= 32 } && SafeDurationHeader().IsMatch(raw) ? raw : null;
    }

    private sealed record QuotaHints(long? RemainingRequests, long? RemainingTokens, string? ResetRequests, string? ResetTokens)
    {
        public bool Any => RemainingRequests is not null || RemainingTokens is not null || ResetRequests is not null || ResetTokens is not null;
    }

    private static (int? Prompt, int? Completion, int? Reasoning) ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return (null, null, null);
        static int? TryInt(JsonElement obj, string prop) =>
            obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var value) && value >= 0 ? value : null;
        var reasoning = usage.TryGetProperty("completion_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object
            ? TryInt(details, "reasoning_tokens") ?? TryInt(usage, "reasoning_tokens")
            : TryInt(usage, "reasoning_tokens");
        return (TryInt(usage, "prompt_tokens"), TryInt(usage, "completion_tokens"), reasoning);
    }
    public async Task<ModelDraft> DraftAsync(DraftInput input, CancellationToken ct)
    {
        var resolved = DraftProvider.Resolve(config, host);
        var (provider, model, external, endpoint, key, spec, _, _, policy) = resolved;
        // Checked against the very values the text is sent with, so a settings reload cannot slip between the two.
        // Consent is an extra condition only: Resolve has already applied every server flag.
        if (external && !input.ExternalProcessingConsent) throw new AiDraftFailure("ai_consent_required", 403);
        if (input.SourceText.Length > 4000) throw new AiDraftFailure("ai_invalid_input", 400);
        ct.ThrowIfCancellationRequested();
        // Diagnostics: fixed fields only. Never a body, header, key, source or suggestion text, or an exception message (its type name only).
        int? httpStatus = null, attempts = 0;
        long? retryAfter = null;
        string? reason = null;
        void Fail(string outcome, Exception? cause = null) => log?.LogWarning(
            "AI draft failed provider={Provider} model={Model} outcome={Outcome} http_status={HttpStatus} retry_after_s={RetryAfterSeconds} attempts={Attempts} reason={Reason} exception_type={ExceptionType}",
            provider, model, outcome, httpStatus, retryAfter, attempts, reason, cause?.GetType().Name);
        AiDraftFailure Invalid(string why) { reason = why; return new("ai_invalid_output", 502); }
        if (!breaker.TryEnter()) { Fail("ai_circuit_open"); throw new AiDraftFailure("ai_circuit_open", 503); }
        var clock = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var system = new { role = "system", content = EditPolicy.Prompt(policy) };
            var user = new { role = "user", content = JsonSerializer.Serialize(input) };
            // The strict policy keeps its one-shot turn pair; the bounded prompt carries its own example.
            var messages = policy == EditMode.Bounded ? new[] { system, user } : new[]
            {
                system,
                new { role = "user", content = JsonSerializer.Serialize(new DraftInput("refine_ticket", "Possible SSD-01 fault; not tested.", "en")) },
                new { role = "assistant", content = "{\"status\":\"suggested\",\"suggestion\":\"Possible SSD-01 fault; not tested.\"}" },
                user
            };
            var hosted = new Dictionary<string, object>
            {
                ["model"] = model,
                ["stream"] = false,
                ["temperature"] = 0,
                [spec.TokenParameter] = resolved.OutputTokens,
                ["response_format"] = DraftWire.ResponseFormat(resolved),
                ["messages"] = messages
            };
            if (resolved.SentReasoningEffort is { } effort) hosted["reasoning_effort"] = effort;
            if (resolved.SentReasoningFormat is { } reasoningFormat) hosted["reasoning_format"] = reasoningFormat;
            object body = provider == "ollama" ? new
            {
                model,
                stream = false,
                think = false,
                options = new { temperature = 0, num_ctx = 2048, num_predict = 128, num_gpu = 0, num_thread = 2 },
                format = DraftWire.Schema,
                messages
            } : hosted;
            for (var attempt = 0; ; attempt++)
            {
                attempts = attempt + 1;
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(body) };
                if (key is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                httpStatus = (int)response.StatusCode;
                var requested = response.Headers.RetryAfter?.Delta ?? (response.Headers.RetryAfter?.Date - DateTimeOffset.UtcNow);
                retryAfter = requested is { } asked ? (long)Math.Ceiling(Math.Max(0, asked.TotalSeconds)) : null;
                // Fixed numeric/duration quota hints only; anything else in a provider header is ignored, never logged.
                var quota = provider == "ollama" ? null : new QuotaHints(
                    SafeHeaderLong(response.Headers, "x-ratelimit-remaining-requests"), SafeHeaderLong(response.Headers, "x-ratelimit-remaining-tokens"),
                    SafeHeaderDuration(response.Headers, "x-ratelimit-reset-requests"), SafeHeaderDuration(response.Headers, "x-ratelimit-reset-tokens"));
                if (quota is { Any: true } && !response.IsSuccessStatusCode)
                    log?.LogInformation("AI draft provider quota provider={Provider} model={Model} http_status={HttpStatus} ratelimit_remaining_requests={RemainingRequests} ratelimit_remaining_tokens={RemainingTokens} ratelimit_reset_requests={ResetRequests} ratelimit_reset_tokens={ResetTokens}",
                        provider, model, httpStatus, quota.RemainingRequests, quota.RemainingTokens, quota.ResetRequests, quota.ResetTokens);
                if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                {
                    if (attempt == 2) throw new AiDraftFailure("ai_unavailable", 503);
                    var delay = requested ?? TimeSpan.FromMilliseconds(200 * (1 << attempt));
                    if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
                    if (delay > TimeSpan.FromSeconds(2)) throw new AiDraftFailure("ai_unavailable", 503);
                    await Task.Delay(delay, timeout.Token);
                    continue;
                }
                if (!response.IsSuccessStatusCode) throw new AiDraftFailure("ai_unavailable", 503);
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                using var buffer = new MemoryStream();
                var bytes = new byte[4096];
                int count;
                while ((count = await stream.ReadAsync(bytes, timeout.Token)) != 0)
                {
                    if (buffer.Length + count > 32768) throw Invalid("over_32k");
                    buffer.Write(bytes, 0, count);
                }
                using var outer = JsonDocument.Parse(buffer.ToArray());
                var choice = provider == "ollama" ? default : outer.RootElement.GetProperty("choices")[0];
                var message = provider == "ollama" ? outer.RootElement.GetProperty("message") : choice.GetProperty("message");
                // A local runtime may omit finish_reason; anything but a normal stop is a truncated, filtered or refused answer.
                if (provider != "ollama" && choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind != JsonValueKind.Null && finish.GetString() != "stop") throw Invalid("finish_reason_not_stop");
                if (message.TryGetProperty("tool_calls", out _) || message.TryGetProperty("function_call", out _) || (message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind != JsonValueKind.Null)) throw Invalid("refusal_or_tool_call");
                using var result = JsonDocument.Parse(message.GetProperty("content").GetString()!);
                if (!result.RootElement.EnumerateObject().Select(x => x.Name).Order().SequenceEqual(new[] { "status", "suggestion" })) throw Invalid("extra_fields");
                var status = result.RootElement.GetProperty("status").GetString();
                var suggestion = result.RootElement.GetProperty("suggestion").GetString();
                if (status is not ("suggested" or "needs_clarification") || suggestion is null) throw Invalid("bad_status");
                if (suggestion.Contains("<think>", StringComparison.OrdinalIgnoreCase) || suggestion.Contains("</think>", StringComparison.OrdinalIgnoreCase)) throw Invalid("leaked_reasoning");
                if (suggestion.Length > 6000) throw Invalid("too_long");
                if (provider != "ollama")
                {
                    var (promptTokens, completionTokens, reasoningTokens) = ReadUsage(outer.RootElement);
                    // Wire evidence for qualification: exactly what was sent and what the provider metered. No text, no reasoning, no key.
                    log?.LogInformation("AI draft completed provider={Provider} model={Model} response_format={ResponseFormat} reasoning_effort={ReasoningEffort} reasoning_format={ReasoningFormat} max_completion_tokens={MaxCompletionTokens} options_sha256={OptionsSha256} http_status={HttpStatus} prompt_tokens={PromptTokens} completion_tokens={CompletionTokens} reasoning_tokens={ReasoningTokens} ratelimit_remaining_requests={RemainingRequests} ratelimit_remaining_tokens={RemainingTokens} ratelimit_reset_requests={ResetRequests} ratelimit_reset_tokens={ResetTokens}",
                        provider, model, hosted["response_format"] is { } rf ? JsonSerializer.SerializeToNode(rf)?["type"]?.GetValue<string>() : null,
                        resolved.SentReasoningEffort, resolved.SentReasoningFormat, resolved.OutputTokens, QualificationBinding.OptionsSha256(resolved), httpStatus,
                        promptTokens, completionTokens, reasoningTokens, quota?.RemainingRequests, quota?.RemainingTokens, quota?.ResetRequests, quota?.ResetTokens);
                }
                breaker.Success();
                return new(status, suggestion, new(provider, external, model, config["Ai:ModelVersion"], DateTimeOffset.UtcNow, clock.Elapsed.TotalMilliseconds, QualificationBinding.Label(resolved, config, host?.EnvironmentName), EditPolicy: EditPolicy.SafetyPolicyVersion(policy)));
            }
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested) { Fail("ai_timeout", e); breaker.Failure(); throw new AiDraftFailure("ai_timeout", 504); }
        catch (Exception e) when (e is IOException or HttpRequestException) { Fail("ai_unavailable", e); breaker.Failure(); throw new AiDraftFailure("ai_unavailable", 503); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        { reason = "malformed_json"; Fail("ai_invalid_output", e); breaker.Failure(); throw new AiDraftFailure("ai_invalid_output", 502); }
        catch (AiDraftFailure e) { Fail(e.Code); breaker.Failure(); throw; }
    }
}

public sealed class DraftProviderCircuit(TimeProvider? time = null)
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;
    private readonly object sync = new();
    private int failures;
    private DateTimeOffset blockedUntil;
    public bool TryEnter() { lock (sync) return clock.GetUtcNow() >= blockedUntil; }
    public void Success() { lock (sync) { failures = 0; blockedUntil = default; } }
    public void Failure()
    {
        lock (sync)
        {
            if (++failures >= 3) blockedUntil = clock.GetUtcNow().AddSeconds(30);
        }
    }
}
