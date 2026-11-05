using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Records the idempotency key and ETag of every RMA write while delegating to the demo adapter.</summary>
internal sealed class RecordingRmaApi(DemoRmaAssessmentApi inner) : IRmaAssessmentApi
{
    public List<(string Operation, string Key, string ETag)> Writes { get; } = [];

    public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct) => inner.ListCasesAsync(ct);

    public Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct) => inner.GetCaseAsync(caseId, ct);

    public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct) => inner.GetHistoryAsync(caseId, ct);

    public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) => inner.GetReportAsync(caseId, ct);

    public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) =>
        Record("start", key, etag, inner.StartAssessmentAsync(caseId, etag, key, ct));

    public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string key, CancellationToken ct) =>
        Record("save", key, etag, inner.SaveAssessmentAsync(caseId, assessment, etag, key, ct));

    public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) =>
        Record("complete", key, etag, inner.CompleteAssessmentAsync(caseId, etag, key, ct));

    private Task<ApiResult<RmaCase>> Record(string operation, string key, string etag, Task<ApiResult<RmaCase>> call)
    {
        Writes.Add((operation, key, etag));
        return call;
    }
}

/// <summary>Delays reads of one case until a gate completes and ignores cancellation (a server that answers late anyway).</summary>
internal sealed class IgnoresCancellationApi(DemoRmaAssessmentApi inner, Guid slowCase, Task gate) : IRmaAssessmentApi
{
    public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct) => inner.ListCasesAsync(ct);

    public async Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct)
    {
        if (caseId == slowCase)
        {
            await gate;
        }

        return await inner.GetCaseAsync(caseId, CancellationToken.None);
    }

    public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct) => inner.GetHistoryAsync(caseId, ct);

    public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) => inner.GetReportAsync(caseId, ct);

    public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => inner.StartAssessmentAsync(caseId, etag, key, ct);

    public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string key, CancellationToken ct) => inner.SaveAssessmentAsync(caseId, assessment, etag, key, ct);

    public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) => inner.CompleteAssessmentAsync(caseId, etag, key, ct);
}

internal static class RmaTestSupport
{
    /// <summary>
    /// Opens a case as the signed-in user. Without a session the demo technician (the assignee of the demo cases) is used, because
    /// the view model offers writes only to the assigned technician; pass a real account's session for the composed backend.
    /// </summary>
    public static async Task<RmaAssessmentViewModel> OpenAsync(IRmaAssessmentApi api, Guid caseId, SessionState? session = null)
    {
        var vm = new RmaAssessmentViewModel(api, session ?? TestSupport.SignedInTechnician());
        await vm.LoadCommand.ExecuteAsync(caseId);
        return vm;
    }

    /// <summary>Opens the case, starts the assessment when it is only assigned, and returns the editable view model.</summary>
    public static async Task<RmaAssessmentViewModel> OpenAssessingAsync(IRmaAssessmentApi api, Guid caseId, SessionState? session = null)
    {
        var vm = await OpenAsync(api, caseId, session);
        if (vm.Stage == CaseStage.Assigned)
        {
            await vm.StartAssessmentCommand.ExecuteAsync(null);
        }

        return vm;
    }

    /// <summary>Fills a complete, valid assessment (one finding, diagnosis, recommendation, one action) without saving it.</summary>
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
        vm.RepairDescription = "Replaced left micro switch";
        vm.RepairParts = "Synthetic switch kit";
        vm.RepairMinutesText = "25";
        vm.AddRepairActionCommand.Execute(null);
    }

    public static readonly Guid TechnicianId = new("d4e5f6a7-0000-4000-8000-0000000000a1");
    public static readonly DateTimeOffset At = new(2026, 10, 2, 9, 30, 0, TimeSpan.FromHours(8));

    /// <summary>A synthetic server case for builder and mapping tests.</summary>
    public static RmaCase SampleCase(CaseStage stage = CaseStage.Assessing, string? findings = null, string? disposition = null, string? evidence = null) => new(
        Guid.Parse("11111111-2222-4333-8444-555555555555"),
        42,
        "GT-RMA-000042",
        Guid.Parse("00000000-0000-0000-0000-0000000000b7"),
        At,
        TechnicianId,
        stage,
        "No video output.",
        "Scratches on the casing.",
        findings ?? AssessmentTextCodec.EncodeFindings([new InspectionFinding("Video port", "No signal on test display", FindingResult.Fail)], "Failed display controller (synthetic)."),
        disposition ?? AssessmentTextCodec.EncodeDisposition(RecommendedDisposition.Swap, "Synthetic."),
        evidence ?? AssessmentTextCodec.EncodeEvidence(["Reflowed connector; parts: none"]),
        new CustomerProduct(Guid.Parse("66666666-7777-4888-8999-000000000000"), "RET-TEST-42", "Example dock X-1 (synthetic)", "SYN-DCK-000042"),
        null,
        3,
        "\"3\"");
}
