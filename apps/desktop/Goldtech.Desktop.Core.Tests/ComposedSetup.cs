using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// TEST-ONLY setup writes that other roles perform in the real system (AssetAdmin registers assets, ServiceStaff takes
/// intake, Supervisor assigns). The desktop product never contains these calls: WPF owns technician work only (AGENTS.md).
/// </summary>
internal static class ComposedSetup
{
    public sealed record SeededAsset(Guid Id, string ServiceTag, string ETag);

    public sealed record SeededCase(Guid Id, string ETag, string Reference, string Serial);

    public static async Task<SeededAsset> RegisterAssetAsync(Account admin, string label)
    {
        var (json, etag) = await SendAsync(admin, "api/v1/assets", new
        {
            description = $"Synthetic {label}",
            specifications = "RAM 16GB; synthetic fixture",
            condition = "Observed functional",
            location = "Pilot lab",
        }, null, HttpStatusCode.Created);
        return new SeededAsset(json.GetProperty("id").GetGuid(), json.GetProperty("serviceTag").GetString()!, etag);
    }

    public static async Task<SeededAsset> AssignAssetAsync(Account supervisor, SeededAsset asset, Guid technicianId)
    {
        var (_, etag) = await SendAsync(supervisor, $"api/v1/assets/{asset.Id}/technician-assignment", new { technicianId, note = "Synthetic assignment" }, asset.ETag, HttpStatusCode.OK);
        return asset with { ETag = etag };
    }

    public static async Task<SeededCase> IntakeCaseAsync(Account staff, string label)
    {
        var serial = $"SYN-{Guid.NewGuid():N}"[..16];
        var (json, etag) = await SendAsync(staff, "api/v1/product-service-cases", new
        {
            customerReference = $"synthetic-customer-{label}",
            model = "Synthetic Mouse",
            serialNumber = serial,
            reportedIssue = "Intermittent connection; no test performed.",
            intakeCondition = "No visible damage reported.",
        }, null, HttpStatusCode.Created);
        return new SeededCase(json.GetProperty("case").GetProperty("id").GetGuid(), etag, json.GetProperty("rma").GetProperty("reference").GetString()!, serial);
    }

    public static async Task<SeededCase> AssignCaseAsync(Account supervisor, SeededCase item, Guid technicianId)
    {
        var (_, etag) = await SendAsync(supervisor, $"api/v1/product-service-cases/{item.Id}/assign", new { technicianId }, item.ETag, HttpStatusCode.OK);
        return item with { ETag = etag };
    }

    public static async Task<(JsonElement Body, string ETag)> SendAsync(Account who, string path, object body, string? etag, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("N"));
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        using var response = await who.Http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(expected, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (json, response.Headers.ETag?.ToString() ?? $"\"{json.GetProperty("version").GetInt64()}\"");
    }
}
