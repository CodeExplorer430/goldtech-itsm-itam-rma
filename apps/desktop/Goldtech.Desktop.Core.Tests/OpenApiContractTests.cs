using System.Text.Json;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// Drift guard against the reviewed contract file (docs/api/openapi-v1.json): every endpoint, header and enum value the
/// desktop adapter relies on must still exist. Skipped when the file is not present in the checkout.
/// </summary>
[Trait("Kind", "Contract")]
public class OpenApiContractTests
{
    private static JsonElement? Load()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "docs", "api", "openapi-v1.json");
            if (File.Exists(file))
            {
                return JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone();
            }
        }

        return null;
    }

    private static JsonElement Require() => Load() ?? throw new SkipException("docs/api/openapi-v1.json not found in this checkout");

    private sealed class SkipException(string reason) : Exception(reason);

    private static JsonElement Op(JsonElement doc, string path, string method) => doc.GetProperty("paths").GetProperty(path).GetProperty(method);

    private static HashSet<string> Headers(JsonElement op) =>
        op.TryGetProperty("parameters", out var ps) ? ps.EnumerateArray().Select(p => p.GetProperty("name").GetString()!).ToHashSet() : [];

    [Fact]
    public void Adapter_endpoints_exist_with_required_headers()
    {
        JsonElement doc;
        try
        {
            doc = Require();
        }
        catch (SkipException e)
        {
            Assert.Skip(e.Message);
            return;
        }

        foreach (var (path, method) in new[]
        {
            ("/api/v1/auth/login", "post"), ("/api/v1/auth/me", "get"), ("/api/v1/auth/logout", "post"),
            ("/api/v1/tickets", "get"), ("/api/v1/tickets/unassigned", "get"),
            ("/api/v1/tickets/{id}", "get"), ("/api/v1/tickets/{id}/history", "get"), ("/api/v1/tickets/{id}/diagnosis", "get"),
        })
        {
            Assert.True(doc.GetProperty("paths").GetProperty(path).TryGetProperty(method, out _), $"{method} {path} missing");
        }

        foreach (var command in new[] { "claim", "start", "worklogs", "findings", "pending", "diagnosis", "resolve" })
        {
            var headers = Headers(Op(doc, $"/api/v1/tickets/{{id}}/{command}", "post"));
            Assert.Contains("If-Match", headers);
            Assert.Contains("Idempotency-Key", headers);
        }

        Assert.Contains("cursor", Headers(Op(doc, "/api/v1/tickets", "get")));
        Assert.Contains("limit", Headers(Op(doc, "/api/v1/tickets", "get")));
        Assert.Contains("cursor", Headers(Op(doc, "/api/v1/tickets/unassigned", "get")));
        Assert.Contains("limit", Headers(Op(doc, "/api/v1/tickets/unassigned", "get")));
    }

    [Fact]
    public void Status_and_source_enums_match_the_client_vocabulary()
    {
        JsonElement doc;
        try
        {
            doc = Require();
        }
        catch (SkipException e)
        {
            Assert.Skip(e.Message);
            return;
        }

        var schemas = doc.GetProperty("components").GetProperty("schemas");
        var statuses = schemas.GetProperty("TicketStatus").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).ToList();

        Assert.Equal(["Open", "Assigned", "InProgress", "Resolved", "Closed"], statuses);
        Assert.All(statuses, s => Assert.NotEqual(TicketStatus.Unknown, TicketPresentation.ParseStatus(s)));
        Assert.Equal(["Web", "Phone", "Viber", "WalkIn", "VoIP"], schemas.GetProperty("TicketSource").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!));
    }
}
