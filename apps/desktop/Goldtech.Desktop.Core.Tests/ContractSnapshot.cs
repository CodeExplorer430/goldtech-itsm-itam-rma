using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// Pinned copy of the frozen backend OpenAPI document (development candidate in draft PR 26) plus a deliberately small
/// validator. Adapter tests run every request they capture, and every canned response they replay, through it so a drifting
/// path, header, query name or body shape fails here instead of at the first real call. The file is a test fixture copy of a
/// backend-owned contract: its hash is pinned so an accidental edit is detected, and it is replaced only by a reviewed update.
/// </summary>
public static partial class ContractSnapshot
{
    public const string Revision = "383d2df18906b0d098599dfd917aa69ab7541e66";
    public const string Sha256 = "d81957a1a7927fc60e972cbd4b5c298265bd66e53ba5247ed5376c4bb69f3692";

    private static readonly Lazy<JsonElement> Doc = new(Load);

    public static JsonElement Document => Doc.Value;

    private static JsonElement Load()
    {
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Contract", "openapi-383d2df.json"));
        var actual = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (actual != Sha256)
        {
            throw new InvalidOperationException($"Contract snapshot hash {actual} does not match the pinned {Sha256}.");
        }

        return JsonDocument.Parse(bytes).RootElement.Clone();
    }

    /// <summary>Synthetic wire example published with the contract (Contract/examples/*.json).</summary>
    public static JsonElement Example(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contract", "examples", name + ".json"))).RootElement.Clone();

    /// <summary>Finds the contract operation for a concrete request URL, or null when the contract has no such route.</summary>
    public static JsonElement? FindOperation(HttpMethod method, string absolutePath)
    {
        var verb = method.Method.ToLowerInvariant();
        var path = absolutePath.StartsWith('/') ? absolutePath : "/" + absolutePath;
        foreach (var entry in Document.GetProperty("paths").EnumerateObject())
        {
            var pattern = "^" + PlaceholderPattern().Replace(Regex.Escape(entry.Name).Replace("\\{", "{").Replace("\\}", "}"), "[^/]+") + "$";
            if (Regex.IsMatch(path, pattern, RegexOptions.CultureInvariant) && entry.Value.TryGetProperty(verb, out var op))
            {
                return op;
            }
        }

        return null;
    }

    /// <summary>Violations of the contract by one captured request (empty = conforms).</summary>
    public static IReadOnlyList<string> Validate(HttpRequestMessage request, string? body)
    {
        var errors = new List<string>();
        var uri = request.RequestUri ?? throw new ArgumentException("request has no URI", nameof(request));
        if (FindOperation(request.Method, uri.AbsolutePath) is not { } op)
        {
            return [$"{request.Method} {uri.AbsolutePath} is not in the contract"];
        }

        var declared = op.TryGetProperty("parameters", out var ps) ? ps.EnumerateArray().ToList() : [];
        foreach (var p in declared.Where(p => p.GetProperty("in").GetString() == "header" && p.TryGetProperty("required", out var r) && r.GetBoolean()))
        {
            var name = p.GetProperty("name").GetString()!;
            if (!request.Headers.Contains(name) && request.Content?.Headers.Contains(name) != true)
            {
                errors.Add($"required header {name} missing");
            }
        }

        var queryNames = declared.Where(p => p.GetProperty("in").GetString() == "query").Select(p => p.GetProperty("name").GetString()!).ToHashSet();
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = Uri.UnescapeDataString(pair.Split('=')[0]);
            if (!queryNames.Contains(key))
            {
                errors.Add($"query parameter {key} is not declared");
            }
        }

        if (request.Headers.TryGetValues("Idempotency-Key", out var keys) && keys.Any(k => string.IsNullOrWhiteSpace(k) || k.Length > 128))
        {
            errors.Add("Idempotency-Key must be nonblank and at most 128 characters");
        }

        if (op.TryGetProperty("requestBody", out var rb) && rb.GetProperty("content").TryGetProperty("application/json", out var media))
        {
            using var parsed = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            Check(media.GetProperty("schema"), parsed.RootElement, "$", errors);
        }
        else if (!string.IsNullOrWhiteSpace(body))
        {
            errors.Add("contract operation takes no request body");
        }

        return errors;
    }

    /// <summary>Violations of the contract by a canned response body for the given status.</summary>
    public static IReadOnlyList<string> ValidateResponse(HttpMethod method, string absolutePath, int status, string json)
    {
        if (FindOperation(method, absolutePath) is not { } op)
        {
            return [$"{method} {absolutePath} is not in the contract"];
        }

        if (!op.GetProperty("responses").TryGetProperty(status.ToString(CultureInfo.InvariantCulture), out var response))
        {
            return [$"status {status} is not declared for {method} {absolutePath}"];
        }

        if (!response.TryGetProperty("content", out var content) || !content.EnumerateObject().Any())
        {
            return [];
        }

        var errors = new List<string>();
        var schema = content.EnumerateObject().First().Value.GetProperty("schema");
        using var parsed = JsonDocument.Parse(json);
        Check(schema, parsed.RootElement, "$", errors);
        return errors;
    }

    public static void AssertValid(HttpRequestMessage request, string? body) =>
        Assert.True(Validate(request, body).Count == 0, string.Join("; ", Validate(request, body)));

    public static void AssertValidResponse(HttpMethod method, string absolutePath, int status, string json) =>
        Assert.True(ValidateResponse(method, absolutePath, status, json).Count == 0, string.Join("; ", ValidateResponse(method, absolutePath, status, json)));

    private static JsonElement Resolve(JsonElement schema)
    {
        while (schema.TryGetProperty("$ref", out var reference))
        {
            var name = reference.GetString()!.Split('/')[^1];
            schema = Document.GetProperty("components").GetProperty("schemas").GetProperty(name);
        }

        return schema;
    }

    private static void Check(JsonElement schemaNode, JsonElement value, string at, List<string> errors)
    {
        var schema = Resolve(schemaNode);
        if (schema.TryGetProperty("oneOf", out var alternatives))
        {
            var passes = alternatives.EnumerateArray().Any(alt =>
            {
                var local = new List<string>();
                Check(alt, value, at, local);
                return local.Count == 0;
            });
            if (!passes)
            {
                errors.Add($"{at}: matches none of the allowed shapes");
            }

            return;
        }

        var types = schema.TryGetProperty("type", out var t)
            ? t.ValueKind == JsonValueKind.Array ? t.EnumerateArray().Select(x => x.GetString()!).ToList() : [t.GetString()!]
            : [];
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (types.Count > 0 && !types.Contains("null"))
            {
                errors.Add($"{at}: null is not allowed");
            }

            return;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                CheckObject(schema, value, at, errors);
                break;
            case JsonValueKind.Array:
                if (schema.TryGetProperty("items", out var items))
                {
                    var index = 0;
                    foreach (var element in value.EnumerateArray())
                    {
                        Check(items, element, $"{at}[{index++}]", errors);
                    }
                }

                break;
            case JsonValueKind.String:
                CheckString(schema, types, value.GetString()!, at, errors);
                break;
            case JsonValueKind.Number:
                if (types.Count > 0 && !types.Contains("integer") && !types.Contains("number"))
                {
                    errors.Add($"{at}: number is not allowed");
                }

                break;
            case JsonValueKind.True or JsonValueKind.False:
                if (types.Count > 0 && !types.Contains("boolean"))
                {
                    errors.Add($"{at}: boolean is not allowed");
                }

                break;
        }
    }

    private static void CheckObject(JsonElement schema, JsonElement value, string at, List<string> errors)
    {
        var props = schema.TryGetProperty("properties", out var p) ? p : default;
        var closed = schema.TryGetProperty("additionalProperties", out var ap) && ap.ValueKind == JsonValueKind.False;
        foreach (var member in value.EnumerateObject())
        {
            if (props.ValueKind == JsonValueKind.Object && props.TryGetProperty(member.Name, out var sub))
            {
                Check(sub, member.Value, $"{at}.{member.Name}", errors);
            }
            else if (closed)
            {
                errors.Add($"{at}.{member.Name}: property is not in the contract");
            }
        }

        if (schema.TryGetProperty("required", out var required))
        {
            foreach (var name in required.EnumerateArray().Select(r => r.GetString()!).Where(n => !value.TryGetProperty(n, out _)))
            {
                errors.Add($"{at}.{name}: required property missing");
            }
        }
    }

    private static void CheckString(JsonElement schema, List<string> types, string text, string at, List<string> errors)
    {
        if (types.Count > 0 && !types.Contains("string") && !types.Contains("integer"))
        {
            errors.Add($"{at}: string is not allowed");
            return;
        }

        if (schema.TryGetProperty("maxLength", out var max) && text.Length > max.GetInt32())
        {
            errors.Add($"{at}: longer than {max.GetInt32()}");
        }

        if (schema.TryGetProperty("minLength", out var min) && text.Length < min.GetInt32())
        {
            errors.Add($"{at}: shorter than {min.GetInt32()}");
        }

        if (schema.TryGetProperty("pattern", out var pattern) && !Regex.IsMatch(text, pattern.GetString()!, RegexOptions.CultureInvariant))
        {
            errors.Add($"{at}: does not match the required pattern");
        }

        if (schema.TryGetProperty("enum", out var allowed) && !allowed.EnumerateArray().Any(a => a.GetString() == text))
        {
            errors.Add($"{at}: not one of the allowed values");
        }

        if (schema.TryGetProperty("format", out var format) && types.Contains("string"))
        {
            var bad = format.GetString() switch
            {
                "uuid" => !Guid.TryParse(text, out _),
                "date-time" => !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                _ => false,
            };
            if (bad)
            {
                errors.Add($"{at}: not a valid {format.GetString()}");
            }
        }
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex PlaceholderPattern();
}
