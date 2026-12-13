using System.Collections.Frozen;
using System.Globalization;

namespace Goldtech.Api.Ai;

// Endpoint is null for a local runtime, whose origin comes from the operator and is checked in DraftProvider.Resolve.
public sealed record DraftProviderSpec(
    string? Endpoint,
    bool External,
    string TokenParameter,
    bool ReasoningEffort,
    bool StrictSchema,
    string? ReasoningFormat = null,
    IReadOnlyList<string>? AllowedReasoningEfforts = null,
    string? DefaultReasoningEffort = null);

// Every provider the adapter may talk to. A name outside this table is refused; matching is case-sensitive.
public static class DraftProviderCatalog
{
    private static readonly string[] GptOssEfforts = ["low", "medium", "high"];
    private static readonly string[] QwenEfforts = ["none", "low", "medium", "high"];
    private static readonly string[] NoEfforts = [];

    private static readonly FrozenDictionary<string, DraftProviderSpec> Specs = new Dictionary<string, DraftProviderSpec>
    {
        ["ollama"] = new(null, false, "num_predict", false, true),
        ["local-compatible"] = new(null, false, "max_tokens", false, false),
        ["openrouter"] = new("https://openrouter.ai/api/v1/chat/completions", true, "max_tokens", false, false),
        ["huggingface"] = new("https://router.huggingface.co/v1/chat/completions", true, "max_tokens", false, false),
        ["groq"] = new("https://api.groq.com/openai/v1/chat/completions", true, "max_completion_tokens", true, true, null, GptOssEfforts, "low"),
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // Explicit per-model Groq capabilities verified against live Groq wire behavior.
    // qwen/qwen3.8-27b uses json_object (json_schema triggers Groq 400 json_validate_failed corruption on Qwen sampling)
    // and sends reasoning_format="hidden" only when reasoning_effort != "none"; our local parser still demands exact {status, suggestion}.
    private static readonly FrozenDictionary<string, Func<DraftProviderSpec, DraftProviderSpec>> GroqModels =
        new Dictionary<string, Func<DraftProviderSpec, DraftProviderSpec>>(StringComparer.Ordinal)
        {
            ["openai/gpt-oss-120b"] = s => s with { ReasoningEffort = true, StrictSchema = true, ReasoningFormat = null, AllowedReasoningEfforts = GptOssEfforts, DefaultReasoningEffort = "low" },
            ["openai/gpt-oss-20b"] = s => s with { ReasoningEffort = true, StrictSchema = true, ReasoningFormat = null, AllowedReasoningEfforts = GptOssEfforts, DefaultReasoningEffort = "low" },
            ["qwen/qwen3.8-27b"] = s => s with { ReasoningEffort = true, StrictSchema = false, ReasoningFormat = "hidden", AllowedReasoningEfforts = QwenEfforts, DefaultReasoningEffort = "none" },
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static bool TryGet(string name, out DraftProviderSpec spec) => Specs.TryGetValue(name, out spec!);

    // The one place that decides what a model may be sent. Unlisted Groq models get json_object and no reasoning effort;
    // our own parser still demands exact {status, suggestion} either way.
    public static DraftProviderSpec ForModel(string provider, DraftProviderSpec spec, string model) =>
        provider != "groq" ? spec
        : GroqModels.TryGetValue(model, out var apply) ? apply(spec)
        : spec with { ReasoningEffort = false, StrictSchema = false, ReasoningFormat = null, AllowedReasoningEfforts = NoEfforts, DefaultReasoningEffort = null };
}

// What the adapter puts on the wire for structured output, shared with the qualification hash so the two cannot drift.
public static class DraftWire
{
    public static readonly object Schema = new { type = "object", properties = new { status = new { type = "string", @enum = new[] { "suggested", "needs_clarification" } }, suggestion = new { type = "string" } }, required = new[] { "status", "suggestion" }, additionalProperties = false };

    // ollama sends the schema itself as `format`; every other provider sends a response_format wrapper around it.
    public static object ResponseFormat(DraftProvider p) => p.Name == "ollama" ? Schema
        : p.Spec.StrictSchema ? new { type = "json_schema", json_schema = new { name = "draft", strict = true, schema = Schema } } : new { type = "json_object" };
}

// One reading of the operator settings, so the adapter, the capability answer and the consent check cannot disagree.
public sealed record DraftProvider(string Name, string Model, bool External, Uri Endpoint, string? Key, DraftProviderSpec Spec, int MaxTokens = 128, string ReasoningEffort = "low", EditMode Policy = EditMode.Punctuation)
{
    // The compiler-generated ToString would print the key into any log line or exception that formats this record.
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append($"Name = {Name}, Model = {Model}, External = {External}, Endpoint = {Endpoint}, Key = {(Key is null ? "null" : "[redacted]")}, Spec = {Spec}, MaxTokens = {MaxTokens}, ReasoningEffort = {ReasoningEffort}, Policy = {Policy}");
        return true;
    }

    // The value of the provider's token-limit parameter exactly as sent, and the reasoning effort/format only when sent at all.
    public int OutputTokens => External ? MaxTokens : 128;
    public string? SentReasoningEffort => Spec.ReasoningEffort ? ReasoningEffort : null;
    public string? SentReasoningFormat => Spec.ReasoningEffort && ReasoningEffort != "none" ? Spec.ReasoningFormat : null;

    public static string NameFrom(IConfiguration config) => config["Ai:Provider"] ?? "ollama";

    // Anything that is not a known local runtime counts as external, so an unknown name is never described as local.
    public static bool IsExternal(string provider) => !DraftProviderCatalog.TryGet(provider, out var spec) || spec.External;

    // A signed-in local daemon sends these tags to its vendor's cloud.
    // shortcut: matches by name only; also turn cloud models off on the runtime before it holds real data.
    public static bool ForwardsToCloud(string? model) => model?.TrimEnd() is { } name &&
        (name.EndsWith("-cloud", StringComparison.OrdinalIgnoreCase) || name.EndsWith(":cloud", StringComparison.OrdinalIgnoreCase));

    public static DraftProvider Resolve(IConfiguration config, IHostEnvironment? host = null)
    {
        if (string.Equals(config["Ai:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) throw new AiDraftFailure("ai_disabled", 503);
        var provider = NameFrom(config);
        var model = config["Ai:Model"];
        if (string.IsNullOrWhiteSpace(model) || model.Length > 200 || !DraftProviderCatalog.TryGet(provider, out var spec) || (!spec.External && ForwardsToCloud(model)))
            throw new AiDraftFailure("ai_configuration", 503);
        if (!spec.External)
        {
            var configured = provider == "ollama" ? config["Ai:OllamaUrl"] ?? "http://127.0.0.1:11434" : config["Ai:LocalUrl"] ?? "http://localhost:8080";
            if (!Uri.TryCreate(configured, UriKind.Absolute, out var origin) || origin.Scheme is not ("http" or "https") || origin.UserInfo.Length != 0 || origin.PathAndQuery != "/" || origin.Fragment.Length != 0 ||
                !(origin.IsLoopback || (provider == "ollama" && origin.AbsoluteUri == "http://ollama:11434/") || (provider == "local-compatible" && origin.AbsoluteUri == "http://inference:8080/")))
                throw new AiDraftFailure("ai_configuration", 503);
            return new(provider, model, false, new(origin, provider == "ollama" ? "/api/chat" : "/v1/chat/completions"), null, spec, Policy: EditPolicy.Resolve(config));
        }
        var isStaging = host is not null
            ? host.IsStaging()
            : string.Equals(config["ASPNETCORE_ENVIRONMENT"] ?? config["DOTNET_ENVIRONMENT"] ?? config["environment"], Environments.Staging, StringComparison.OrdinalIgnoreCase);
        if (config["Ai:AllowExternalSynthetic"] != "true" || config["Ai:SyntheticDataOnly"] != "true" || !isStaging)
            throw new AiDraftFailure("ai_configuration", 503);
        var key = config[$"Ai:{provider}:ApiKey"];
        if (string.IsNullOrWhiteSpace(key) || key.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) throw new AiDraftFailure("ai_configuration", 503);
        var tokens = 1024;
        if (config["Ai:MaxCompletionTokens"] is { } raw && (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out tokens) || tokens is < 128 or > 2048))
            throw new AiDraftFailure("ai_configuration", 503);
        var modelSpec = DraftProviderCatalog.ForModel(provider, spec, model);
        string effort;
        if (modelSpec.ReasoningEffort)
        {
            effort = config["Ai:ReasoningEffort"] ?? modelSpec.DefaultReasoningEffort ?? "low";
            if (modelSpec.AllowedReasoningEfforts is null || !modelSpec.AllowedReasoningEfforts.Contains(effort, StringComparer.Ordinal))
                throw new AiDraftFailure("ai_configuration", 503);
        }
        else
        {
            if (!string.IsNullOrEmpty(config["Ai:ReasoningEffort"]))
                throw new AiDraftFailure("ai_configuration", 503);
            effort = "low";
        }
        return new(provider, model, true, new(modelSpec.Endpoint!), key, modelSpec, tokens, effort, EditPolicy.Resolve(config));
    }
}
