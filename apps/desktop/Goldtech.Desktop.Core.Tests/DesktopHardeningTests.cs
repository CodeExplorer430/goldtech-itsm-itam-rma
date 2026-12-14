using System.Net;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

[Trait("Kind", "Unit")]
public sealed class DesktopHardeningTests
{
    private static readonly Guid TechId = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid CaseId = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ProductId = new("33333333-3333-3333-3333-333333333333");
    private static readonly Guid AssetId = new("44444444-4444-4444-4444-444444444444");
    private static readonly Guid ComponentId = new("55555555-5555-5555-5555-555555555555");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SessionState_GetSnapshot_never_mixes_token_and_user_across_concurrent_sessions()
    {
        var session = new SessionState();
        var exp = DateTimeOffset.UtcNow.AddHours(1);
        var userA = new CurrentUser(Guid.NewGuid(), ["Technician"]);
        var userB = new CurrentUser(Guid.NewGuid(), ["Technician"]);
        var inconsistencies = 0;
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

        var writer = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                session.SignIn(new LoginResult("tok-A", exp), userA);
                session.SignOut();
                session.SignIn(new LoginResult("tok-B", exp), userB);
            }
        }, Ct);

        var reader = Task.Run(() =>
        {
            while (!cts.IsCancellationRequested)
            {
                var snap = session.GetSnapshot();
                var valid = (snap.AccessToken is null && snap.User is null)
                    || (snap.AccessToken == "tok-A" && snap.User?.Id == userA.Id)
                    || (snap.AccessToken == "tok-B" && snap.User?.Id == userB.Id);
                if (!valid)
                {
                    Interlocked.Increment(ref inconsistencies);
                }
            }
        }, Ct);

        await Task.WhenAll(writer, reader);
        Assert.Equal(0, inconsistencies);
    }

    [Fact]
    public void PortalLinks_rejects_unapproved_origins_and_permits_explicitly_approved_origin()
    {
        var apiOrigin = new Uri("https://goldtech-service-portal.onrender.com");
        const string approvedOrigins = "https://portal.goldtech.example";

        // Unapproved arbitrary HTTPS origin must be rejected (F-44).
        Assert.Null(PortalLinks.TryBuildApprovedManualIntakeUri("https://evil.example", approvedOrigins, apiOrigin));
        Assert.Null(PortalLinks.TryBuildApprovedManualIntakeUri("https://user:pass@portal.goldtech.example", approvedOrigins, apiOrigin));
        Assert.Null(PortalLinks.TryBuildApprovedManualIntakeUri("http://portal.goldtech.example", approvedOrigins, apiOrigin));
        Assert.Null(PortalLinks.ResolveManualIntakeUri("https://evil.example", null, apiOrigin, approvedOrigins));

        // Explicit API-origin fallback works when no portal override is provided.
        var fallback = PortalLinks.ResolveManualIntakeUri(null, null, apiOrigin, approvedOrigins);
        Assert.Equal(new Uri("https://goldtech-service-portal.onrender.com/manual-intake"), fallback);

        // Approved alternate portal origin succeeds.
        var approvedUri = PortalLinks.TryBuildApprovedManualIntakeUri("https://portal.goldtech.example", approvedOrigins, apiOrigin);
        Assert.Equal(new Uri("https://portal.goldtech.example/manual-intake"), approvedUri);
    }

    [Fact]
    public async Task RmaAssessmentViewModel_cancels_in_flight_write_on_signout_and_blocks_reconfirmation_completion()
    {
        var session = new SessionState();
        session.SignIn(new LoginResult("tok-1", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(TechId, ["Technician"]));

        var assignedCase = new RmaCase(
            CaseId, 10, "RMA-2026-0010", Guid.NewGuid(), DateTimeOffset.UtcNow, TechId,
            CaseStage.Assessing, "No display", "Scratched",
            "Faulty GPU", "Recommend swap", "- Replaced GPU",
            new CustomerProduct(ProductId, "CUST-1", "RTX 4060", "SN-1"),
            null, 3, "\"3\"", AssessmentReconfirmationRequired: true);

        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new StubRmaApi(assignedCase, started);
        var vm = new RmaAssessmentViewModel(api, session);

        await vm.LoadAsync(CaseId, Ct);
        Assert.NotNull(vm.CompleteBlockedReason);
        Assert.Contains("reassigned", vm.CompleteBlockedReason, StringComparison.OrdinalIgnoreCase);
        Assert.False(vm.CompleteEvaluationCommand.CanExecute(null));

        // Unmodified save MUST remain enabled when AssessmentReconfirmationRequired is true so receiving tech is never deadlocked.
        Assert.False(vm.IsDraftDirty);
        Assert.True(vm.SaveDraftCommand.CanExecute(null));

        // Kick off SaveDraft without dummy edits, then sign out while write is in-flight.
        var saveTask = vm.SaveDraftCommand.ExecuteAsync(null);
        var writeToken = await started.Task.WaitAsync(TimeSpan.FromSeconds(2), Ct);
        Assert.True(writeToken.CanBeCanceled);

        session.SignOut();
        await saveTask.WaitAsync(TimeSpan.FromSeconds(2), Ct);
        Assert.True(writeToken.IsCancellationRequested);
        Assert.False(vm.IsWriting);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public async Task Pagination_adapters_reject_repeated_or_non_advancing_cursors()
    {
        var ticketId = Guid.NewGuid();
        var ticketCalls = 0;
        var ticketApi = new HttpTicketApi(StubHandler.Client(new StubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/history", StringComparison.Ordinal))
            {
                ticketCalls++;
                return StubHandler.Json("""{"items":[{"id":5,"actorId":"11111111-1111-1111-1111-111111111111","action":"start","text":null,"at":"2026-11-01T10:01:00+00:00"}],"nextCursor":5}""");
            }

            if (path.EndsWith("/diagnosis", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return StubHandler.Json($$"""{"id":"{{ticketId}}","requesterId":"{{TechId}}","reportedBy":"{{TechId}}","technicianId":"{{TechId}}","title":"T","description":"D","sourceChannel":"Web","status":"Open","version":1,"findings":null,"workCycle":0,"verifiedDiagnosisId":null,"createdAt":"2026-11-01T10:00:00+00:00"}""");
        })));

        var ticketDetail = await ticketApi.GetDetailAsync(ticketId, Ct);
        Assert.False(ticketDetail.IsSuccess);
        Assert.Equal("invalid_response", ticketDetail.Error!.Code);
        Assert.Equal(2, ticketCalls);

        var assetCalls = 0;
        var assetApi = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(_ =>
        {
            assetCalls++;
            return StubHandler.Json($$"""{"items":[],"nextCursor":"{{ComponentId}}"}""");
        })));
        var assetRecords = await assetApi.GetRecordsAsync(new InternalAssetId(AssetId), Ct);
        Assert.False(assetRecords.IsSuccess);
        Assert.Equal("invalid_response", assetRecords.Error!.Code);
        Assert.Equal(2, assetCalls);

        var rmaCalls = 0;
        var rmaApi = new HttpRmaAssessmentApi(StubHandler.Client(new StubHandler(_ =>
        {
            rmaCalls++;
            return StubHandler.Json("""{"items":[],"nextCursor":10}""");
        })));
        var rmaList = await rmaApi.ListCasesAsync(Ct);
        Assert.False(rmaList.IsSuccess);
        Assert.Equal("invalid_response", rmaList.Error!.Code);
        Assert.Equal(2, rmaCalls);

        var tagCalls = 0;
        var tagApi = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(_ =>
        {
            tagCalls++;
            return StubHandler.Json($$"""{"items":[],"nextCursor":"{{ComponentId}}"}""");
        })));
        var tagLookup = await AssetLookup.FindByTagAsync(tagApi, "GT-IT-9999", Ct);
        Assert.False(tagLookup.IsSuccess);
        Assert.Equal("invalid_response", tagLookup.Error!.Code);
        Assert.Equal(2, tagCalls);
    }

    [Fact]
    public async Task Contract_adapters_support_installedComponentId_and_ticket_draft_origins()
    {
        string? sentChangeBody = null;
        var assetApi = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(req =>
        {
            sentChangeBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return StubHandler.Json($$"""{"id":"{{AssetId}}","serviceTag":"GT-IT-0001","description":"PC","specifications":"16GB","condition":"Good","location":"HQ","custodianId":null,"technicianId":"{{TechId}}","version":2,"createdAt":"2026-11-01T10:00:00+00:00"}""");
        })));

        var change = new ComponentChange(null, null, "Slot A", "Reinstalled tested RAM", InstalledComponentId: ComponentId);
        var changeRes = await assetApi.RecordComponentChangeAsync(new InternalAssetId(AssetId), change, "\"1\"", "idem-1", Ct);
        Assert.True(changeRes.IsSuccess);
        Assert.Contains($"\"installedComponentId\":\"{ComponentId}\"", sentChangeBody!, StringComparison.Ordinal);
        Assert.DoesNotContain("newComponent", sentChangeBody!, StringComparison.Ordinal);

        var originId = Guid.NewGuid();
        var ticketApi = new HttpTicketApi(StubHandler.Client(new StubHandler(req =>
        {
            Assert.Contains("/draft-origins?limit=25", req.RequestUri!.PathAndQuery, StringComparison.Ordinal);
            return StubHandler.Json($$"""{"items":[{"id":"{{originId}}","ticketId":"{{CaseId}}","actorId":"{{TechId}}","operation":"worklog","sourceText":"raw","acceptedText":"clean","acceptedTicketVersion":2,"at":"2026-12-01T10:00:00+00:00"}],"nextCursor":null}""");
        })));

        var origins = await ticketApi.GetDraftOriginsAsync(CaseId, null, 25, Ct);
        Assert.True(origins.IsSuccess);
        var item = Assert.Single(origins.Value!.Items);
        Assert.Equal(originId, item.Id);
        Assert.Equal("worklog", item.Operation);
    }

    private sealed class StubRmaApi(RmaCase rmaCase, TaskCompletionSource<CancellationToken> started) : IRmaAssessmentApi
    {
        public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct) =>
            Task.FromResult(ApiResult<RmaCaseList>.Ok(new RmaCaseList([rmaCase], false)));

        public Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct) =>
            Task.FromResult(ApiResult<RmaCase>.Ok(rmaCase));

        public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct) =>
            Task.FromResult(ApiResult<ServiceHistory>.Ok(new ServiceHistory([], false)));

        public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) =>
            Task.FromResult(ApiResult<RmaReportData>.Ok(new RmaReportData(rmaCase, true)));

        public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct) =>
            Task.FromResult(ApiResult<RmaCase>.Ok(rmaCase));

        public async Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string idempotencyKey, CancellationToken ct)
        {
            started.TrySetResult(ct);
            await Task.Delay(Timeout.Infinite, ct);
            return ApiResult<RmaCase>.Ok(rmaCase);
        }

        public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct) =>
            Task.FromResult(ApiResult<RmaCase>.Ok(rmaCase));
    }
}
