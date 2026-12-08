using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Desktop.Core.Assets;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// TEST-ONLY asset setup performed by roles other than the technician (AssetAdmin registers and reads the QR token and moves
/// custody, Supervisor assigns, field staff record inspections). The desktop product never contains these calls.
/// </summary>
internal static class AssetSetup
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Registers a synthetic asset (AssetAdmin) and assigns it to the fixture technician (Supervisor).</summary>
    public static async Task<ComposedSetup.SeededAsset> SeedAssignedAsync(BackendFixture fx, string label) =>
        await ComposedSetup.AssignAssetAsync(fx.Supervisor, await ComposedSetup.RegisterAssetAsync(fx.AssetAdmin!, label), fx.Technician.User.Id);

    public static string UniqueSerial() => $"IT-{Guid.NewGuid():N}"[..20];

    /// <summary>The QR token exists in the response for AssetAdmin only; this reads it through that account.</summary>
    public static async Task<string> QrTokenAsync(Account admin, Guid assetId)
    {
        using var response = await admin.Http.GetAsync($"api/v1/assets/{assetId}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return json.GetProperty("qrToken").GetString()!;
    }

    public static async Task<string> ETagAsync(Account who, Guid assetId)
    {
        using var response = await who.Http.GetAsync($"api/v1/assets/{assetId}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.ETag!.ToString();
    }

    /// <summary>AssetAdmin moves custody. It bumps the asset version, which is how a "second editor" is simulated.</summary>
    public static async Task TransferCustodyAsync(Account admin, Guid assetId, Guid? userId) =>
        await ComposedSetup.SendAsync(admin, $"api/v1/assets/{assetId}/custody", new { userId, note = "Synthetic custody change" }, await ETagAsync(admin, assetId), HttpStatusCode.OK);

    /// <summary>Counts the asset's component-change records through a raw GET, independent of the code under test.</summary>
    public static async Task<int> CountChangesAsync(Account who, Guid assetId)
    {
        using var response = await who.Http.GetAsync($"api/v1/assets/{assetId}/component-changes?limit=100", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return json.GetProperty("items").GetArrayLength();
    }

    /// <summary>The field app records inspections (Flutter-owned); WPF only reads them.</summary>
    public static async Task AddInspectionAsync(Account technician, Guid assetId) =>
        await ComposedSetup.SendAsync(
            technician,
            $"api/v1/assets/{assetId}/inspections",
            new { observation = "Synthetic observation; no test performed.", conditionObserved = "Observed functional" },
            await ETagAsync(technician, assetId),
            HttpStatusCode.OK);

    /// <summary>
    /// Forwards to a real client but, once armed, throws after the server has handled the next POST, as a dropped connection would.
    /// The server applied the request; the caller never saw the answer.
    /// </summary>
    public sealed class LoseNextPostResponseHandler(HttpClient inner) : HttpMessageHandler
    {
        public bool LoseNextPost { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var forwarded = new HttpRequestMessage(request.Method, request.RequestUri) { Content = request.Content }; // a message can be sent only once
            foreach (var header in request.Headers)
            {
                forwarded.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            var response = await inner.SendAsync(forwarded, cancellationToken);
            if (LoseNextPost && request.Method == HttpMethod.Post)
            {
                LoseNextPost = false;
                response.Dispose();
                throw new HttpRequestException("simulated connection loss after the server handled the request");
            }

            return response;
        }
    }
}
