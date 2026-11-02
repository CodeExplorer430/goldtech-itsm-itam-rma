using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Records the idempotency key and ETag of every RMA write while delegating to the demo adapter.</summary>
internal sealed class RecordingRmaApi(DemoRmaAssessmentApi inner) : IRmaAssessmentApi
{
    public List<(string Key, string ETag)> Writes { get; } = [];

    public Task<ApiResult<IReadOnlyList<RmaCaseSummary>>> FindCasesAsync(string query, CancellationToken ct) => inner.FindCasesAsync(query, ct);

    public Task<ApiResult<RmaAssessment>> GetAssessmentAsync(Guid caseId, CancellationToken ct) => inner.GetAssessmentAsync(caseId, ct);

    public Task<ApiResult<RmaAssessment>> SaveDraftAsync(Guid caseId, AssessmentDraft draft, string etag, string key, CancellationToken ct) =>
        Record(key, etag, inner.SaveDraftAsync(caseId, draft, etag, key, ct));

    public Task<ApiResult<RmaAssessment>> AddRepairActionAsync(Guid caseId, RepairActionInput action, string etag, string key, CancellationToken ct) =>
        Record(key, etag, inner.AddRepairActionAsync(caseId, action, etag, key, ct));

    public Task<ApiResult<RmaAssessment>> CompleteEvaluationAsync(Guid caseId, string etag, string key, CancellationToken ct) =>
        Record(key, etag, inner.CompleteEvaluationAsync(caseId, etag, key, ct));

    private Task<ApiResult<RmaAssessment>> Record(string key, string etag, Task<ApiResult<RmaAssessment>> call)
    {
        Writes.Add((key, etag));
        return call;
    }
}

internal static class RmaTestSupport
{
    public static async Task<RmaAssessmentViewModel> OpenAsync(IRmaAssessmentApi api, Guid caseId, SessionState? session = null)
    {
        var vm = new RmaAssessmentViewModel(api, session);
        await vm.LoadCommand.ExecuteAsync(caseId);
        return vm;
    }

    /// <summary>Fills a complete, valid draft (one finding, diagnosis, recommendation) without saving it.</summary>
    public static void FillDraft(RmaAssessmentViewModel vm, string notes = "Synthetic recommendation note.")
    {
        vm.AddFindingRowCommand.Execute(null);
        var row = vm.FindingRows[^1];
        row.Area = "Left switch";
        row.Observation = "Switch tester shows chatter on 3 of 10 presses";
        row.Result = FindingResult.Fail;
        vm.DiagnosisText = "Worn micro switch (synthetic).";
        vm.SelectedDisposition = RecommendedDisposition.Repair;
        vm.RecommendationNotes = notes;
    }
}

/// <summary>Delays reads of one case until a gate completes and ignores cancellation (a server that answers late anyway).</summary>
internal sealed class IgnoresCancellationApi(DemoRmaAssessmentApi inner, Guid slowCase, Task gate) : IRmaAssessmentApi
{
    public Task<ApiResult<IReadOnlyList<RmaCaseSummary>>> FindCasesAsync(string query, CancellationToken ct) => inner.FindCasesAsync(query, ct);

    public async Task<ApiResult<RmaAssessment>> GetAssessmentAsync(Guid caseId, CancellationToken ct)
    {
        if (caseId == slowCase)
        {
            await gate;
        }

        return await inner.GetAssessmentAsync(caseId, CancellationToken.None);
    }

    public Task<ApiResult<RmaAssessment>> SaveDraftAsync(Guid caseId, AssessmentDraft draft, string etag, string key, CancellationToken ct) => inner.SaveDraftAsync(caseId, draft, etag, key, ct);

    public Task<ApiResult<RmaAssessment>> AddRepairActionAsync(Guid caseId, RepairActionInput action, string etag, string key, CancellationToken ct) => inner.AddRepairActionAsync(caseId, action, etag, key, ct);

    public Task<ApiResult<RmaAssessment>> CompleteEvaluationAsync(Guid caseId, string etag, string key, CancellationToken ct) => inner.CompleteEvaluationAsync(caseId, etag, key, ct);
}
