using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// TEST-ONLY helpers for the RMA integration tests: roles other than the technician (ServiceStaff intake and release, Supervisor
/// assignment) and raw calls the desktop product deliberately does not contain. Synthetic data only.
/// </summary>
internal static class RmaSetup
{
    public const string CasesPath = "api/v1/product-service-cases";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>ServiceStaff takes intake, the Supervisor assigns the case to the fixture technician.</summary>
    public static async Task<ComposedSetup.SeededCase> AssignedCaseAsync(BackendFixture fx, string label, Account? technician = null) =>
        await ComposedSetup.AssignCaseAsync(fx.Supervisor, await ComposedSetup.IntakeCaseAsync(fx.ServiceStaff!, label), (technician ?? fx.Technician).User.Id);

    /// <summary>What Web staff do after the technical assessment: record the release. Never part of the desktop product.</summary>
    public static async Task ReleaseAsync(Account staff, Guid caseId, string etag) =>
        await ComposedSetup.SendAsync(
            staff,
            $"{CasesPath}/{caseId}/release",
            new { recipientReference = "synthetic-recipient-01", externalApprovalReference = "synthetic-paper-reference-01" },
            etag,
            HttpStatusCode.OK);

    /// <summary>A raw POST that is expected to be refused: returns the status and the stable error code.</summary>
    public static async Task<(HttpStatusCode Status, string? Code)> RefusedPostAsync(Account who, string path, object body, string etag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("N"));
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        using var response = await who.Http.SendAsync(request, Ct);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (response.StatusCode, json.TryGetProperty("code", out var code) ? code.GetString() : null);
    }

    /// <summary>Raw GET of a JSON body (status asserted), for comparing server truth with what the view models show.</summary>
    public static async Task<JsonElement> GetJsonAsync(Account who, string path)
    {
        using var response = await who.Http.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        ContractSnapshot.AssertValidResponse(HttpMethod.Get, "/" + path.Split('?')[0], 200, json.GetRawText());
        return json;
    }

    /// <summary>Start (unless already started), save one valid assessment and complete it through the real adapter. Returns the Assessed case.</summary>
    public static async Task<RmaCase> AssessedCaseAsync(HttpRmaAssessmentApi api, Guid caseId)
    {
        var current = (await api.GetCaseAsync(caseId, Ct)).Value!;
        var started = current.Stage == CaseStage.Assigned ? await api.StartAssessmentAsync(caseId, current.ETag, Key(), Ct) : ApiResult<RmaCase>.Ok(current);
        Assert.True(started.IsSuccess, started.Error?.Code);
        var text = new AssessmentText(
            AssessmentTextCodec.EncodeFindings([new InspectionFinding("Port", "No signal", FindingResult.Fail)], "Controller fault (synthetic)."),
            AssessmentTextCodec.EncodeDisposition(RecommendedDisposition.Swap, "Synthetic."),
            AssessmentTextCodec.EncodeEvidence(["Reseated the cable; fault unchanged"]));
        var saved = await api.SaveAssessmentAsync(caseId, text, started.Value!.ETag, Key(), Ct);
        Assert.True(saved.IsSuccess, saved.Error?.Code);
        var done = await api.CompleteAssessmentAsync(caseId, saved.Value!.ETag, Key(), Ct);
        Assert.True(done.IsSuccess, done.Error?.Code);
        return done.Value!;
    }

    public static string Key() => Guid.NewGuid().ToString("N");
}
