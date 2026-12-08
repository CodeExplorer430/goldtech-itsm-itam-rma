using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// REAL composed-backend sanity checks (opt-in, GOLDTECH_IT_COMPOSED=1). They document the assumptions the module E2E tests
/// rely on: bearer writes need no CSRF token, role seeding works, and the AI route answers through the fake model runtime.
/// </summary>
[Trait("Kind", "Integration")]
public class ComposedHarnessTests(BackendFixture fx)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Require() => Assert.SkipUnless(fx.Composed, "Set GOLDTECH_IT_COMPOSED=1 with the composed backend (tools/composed-backend.sh) to run these checks.");

    [Fact]
    public async Task Seeded_asset_and_case_are_visible_to_the_assigned_technician_only()
    {
        Require();
        var asset = await ComposedSetup.AssignAssetAsync(fx.Supervisor, await ComposedSetup.RegisterAssetAsync(fx.AssetAdmin!, "harness"), fx.Technician.User.Id);
        var item = await ComposedSetup.AssignCaseAsync(fx.Supervisor, await ComposedSetup.IntakeCaseAsync(fx.ServiceStaff!, "harness"), fx.Technician.User.Id);

        using var mine = await fx.Technician.Http.GetAsync($"api/v1/assets/{asset.Id}", Ct);
        using var theirs = await fx.OtherTechnician!.Http.GetAsync($"api/v1/assets/{asset.Id}", Ct);
        using var myCase = await fx.Technician.Http.GetAsync($"api/v1/product-service-cases/{item.Id}", Ct);
        using var theirCase = await fx.OtherTechnician.Http.GetAsync($"api/v1/product-service-cases/{item.Id}", Ct);

        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, theirs.StatusCode);
        Assert.Equal(HttpStatusCode.OK, myCase.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, theirCase.StatusCode);
        Assert.StartsWith("\"", mine.Headers.ETag!.ToString());
    }

    [Fact]
    public async Task Ai_route_answers_a_bearer_request_through_the_fake_model_without_a_csrf_token()
    {
        Require();
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/ai/document-drafts")
        {
            Content = JsonContent.Create(new { task = "refine_ticket", sourceText = "Hindi pa tested ang PC-004 possible cable fault", language = "taglish" }),
        };

        using var response = await fx.Requester.Http.SendAsync(request, Ct);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("suggested", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("requiresUserReview").GetBoolean());
        Assert.Equal("Hindi pa tested ang PC-004 possible cable fault", body.GetProperty("sourceText").GetString());
        ContractSnapshot.AssertValidResponse(HttpMethod.Post, "/api/v1/ai/document-drafts", 200, body.GetRawText());
    }
}
