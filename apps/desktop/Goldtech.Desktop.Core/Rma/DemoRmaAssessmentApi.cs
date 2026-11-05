using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// DEMO / TEST ONLY. In-memory implementation of the RMA port with synthetic fixtures, selected only by <c>--demo</c>. It
/// mimics the published server rules (If-Match 412, idempotent replay, Assigned/Assessing/Assessed lifecycle, blank and length
/// checks, 404 for a case owned by another technician) and is NOT evidence of backend behavior. All names, serials and
/// references are invented.
/// </summary>
public sealed class DemoRmaAssessmentApi : IRmaAssessmentApi
{
    public static readonly Guid AssignedCaseId = new("e1000000-0000-4000-8000-0000000000c1");
    public static readonly Guid AssessingCaseId = new("e2000000-0000-4000-8000-0000000000c2");
    public static readonly Guid AssessedCaseId = new("e3000000-0000-4000-8000-0000000000c3");
    public static readonly Guid ReleasedCaseId = new("e4000000-0000-4000-8000-0000000000c4");
    public static readonly Guid RawTextCaseId = new("e5000000-0000-4000-8000-0000000000c5");
    public static readonly Guid OtherTechnicianCaseId = new("e6000000-0000-4000-8000-0000000000c6");

    private static readonly Guid TechnicianId = DemoTicketApi.TechnicianId;
    private static readonly Guid OtherTechnicianId = new("d4e5f6a7-0000-4000-8000-0000000000a9");
    private static readonly Guid IntakeClerkId = new("00000000-0000-0000-0000-0000000000b7");
    private static readonly DateTimeOffset Epoch = new(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly object _gate = new();
    private readonly Dictionary<Guid, RmaCase> _cases = [];
    private readonly Dictionary<Guid, List<ServiceHistoryEntry>> _events = [];
    private readonly Dictionary<string, (string Signature, RmaCase Result)> _replay = [];
    private long _eventId;

    public DemoRmaAssessmentApi()
    {
        Seed(AssignedCaseId, 1, "Example wireless mouse M-100 (synthetic)", "SYN-MSE-000001", "Left button registers double clicks intermittently.", CaseStage.Assigned, TechnicianId);
        Seed(AssessingCaseId, 2, "Example keyboard K-7 (synthetic)", "SYN-KBD-000002", "Several keys unresponsive.", CaseStage.Assessing, TechnicianId);
        Seed(AssessedCaseId, 3, "Example monitor D-24 (synthetic)", "SYN-MON-000003", "Panel shows a vertical line.", CaseStage.Assessed, TechnicianId);
        Seed(ReleasedCaseId, 4, "Example webcam W-3 (synthetic)", "SYN-CAM-000004", "Image is out of focus.", CaseStage.Released, TechnicianId);
        Seed(RawTextCaseId, 5, "Example headset H-9 (synthetic)", "SYN-HDS-000005", "No sound from the right ear cup.", CaseStage.Assessing, TechnicianId);
        Seed(OtherTechnicianCaseId, 6, "Example dock X-1 (synthetic)", "SYN-DCK-000006", "No video output.", CaseStage.Assigned, OtherTechnicianId);
    }

    /// <summary>One-shot injected failure for the next call.</summary>
    public ApiError? NextError { get; set; }

    /// <summary>Delays every write until completed (slow-server simulation).</summary>
    public Task? WriteGate { get; set; }

    /// <summary>Delays reads of one case until completed (async race simulation).</summary>
    public Dictionary<Guid, Task> ReadGates { get; } = [];

    public int WriteCount { get; private set; }

    public void BumpVersion(Guid caseId)
    {
        lock (_gate)
        {
            var c = _cases[caseId];
            _cases[caseId] = c with { Version = c.Version + 1, ETag = $"\"{c.Version + 1}\"" };
        }
    }

    public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(TakeError() is { } error
                ? ApiResult<RmaCaseList>.Fail(error)
                : ApiResult<RmaCaseList>.Ok(new RmaCaseList([.. Visible().OrderBy(c => c.Number)], false)));
        }
    }

    public async Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ReadGates.TryGetValue(caseId, out var gate))
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
        }

        lock (_gate)
        {
            return TakeError() is { } error ? ApiResult<RmaCase>.Fail(error) : Found(caseId);
        }
    }

    public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(
                TakeError() is { } error ? ApiResult<ServiceHistory>.Fail(error)
                : !IsVisible(caseId) ? ApiResult<ServiceHistory>.Fail(NotFound())
                : ApiResult<ServiceHistory>.Ok(new ServiceHistory([.. _events[caseId]], false)));
        }
    }

    public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(
                TakeError() is { } error ? ApiResult<RmaReportData>.Fail(error)
                : !IsVisible(caseId) ? ApiResult<RmaReportData>.Fail(NotFound())
                : ApiResult<RmaReportData>.Ok(new RmaReportData(_cases[caseId], _cases[caseId].Stage is not (CaseStage.Assessed or CaseStage.Released))));
        }
    }

    public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) =>
        WriteAsync(caseId, "start", string.Empty, etag, key, ct, current =>
            current.Stage != CaseStage.Assigned ? Reject(ApiErrorKind.Rejected, "invalid_transition") : (current with { Stage = CaseStage.Assessing }, null), null);

    public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string key, CancellationToken ct) =>
        WriteAsync(caseId, "assessment", assessment.Signature(), etag, key, ct, current =>
        {
            if (current.Stage != CaseStage.Assessing)
            {
                return Reject(ApiErrorKind.Rejected, "invalid_transition");
            }

            return Blank(assessment.Findings) || Blank(assessment.Disposition) || Blank(assessment.Evidence)
                || assessment.Findings.Length > AssessmentTextCodec.MaxLongText || assessment.Evidence.Length > AssessmentTextCodec.MaxLongText
                || assessment.Disposition.Length > AssessmentTextCodec.MaxDisposition
                ? Reject(ApiErrorKind.Validation, "invalid_assessment")
                : (current with { Findings = assessment.Findings, Disposition = assessment.Disposition, Evidence = assessment.Evidence }, null);
        }, assessment.Disposition);

    public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string key, CancellationToken ct) =>
        WriteAsync(caseId, "complete", string.Empty, etag, key, ct, current =>
            current.Stage != CaseStage.Assessing ? Reject(ApiErrorKind.Rejected, "invalid_transition")
            : !current.HasSavedAssessment ? Reject(ApiErrorKind.Rejected, "assessment_required")
            : (current with { Stage = CaseStage.Assessed }, null), null);

    private async Task<ApiResult<RmaCase>> WriteAsync(
        Guid caseId, string op, string payload, string etag, string key, CancellationToken ct,
        Func<RmaCase, (RmaCase? Changed, ApiError? Error)> change, string? summary)
    {
        ct.ThrowIfCancellationRequested();
        if (WriteGate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return ApiResult<RmaCase>.Fail(error);
            }

            if (!IsVisible(caseId))
            {
                return ApiResult<RmaCase>.Fail(NotFound());
            }

            var current = _cases[caseId];
            var signature = $"{op}|{caseId}|{etag}|{payload}";
            var replayKey = $"{op}|{caseId}|{key}";
            if (_replay.TryGetValue(replayKey, out var prior))
            {
                return prior.Signature == signature
                    ? ApiResult<RmaCase>.Ok(prior.Result)
                    : ApiResult<RmaCase>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "idempotency_mismatch"));
            }

            if (etag != current.ETag)
            {
                return ApiResult<RmaCase>.Fail(new ApiError(ApiErrorKind.StaleVersion, Code: "stale_version"));
            }

            var (changed, rejected) = change(current);
            if (rejected is not null)
            {
                return ApiResult<RmaCase>.Fail(rejected);
            }

            WriteCount++;
            var updated = changed! with { Version = current.Version + 1, ETag = $"\"{current.Version + 1}\"" };
            _cases[caseId] = updated;
            _events[caseId].Add(new ServiceHistoryEntry(++_eventId, TechnicianId, op, updated.Stage.ToString(), summary, Now()));
            _replay[replayKey] = (signature, updated);
            return ApiResult<RmaCase>.Ok(updated);
        }
    }

    private static (RmaCase?, ApiError?) Reject(ApiErrorKind kind, string code) => (null, new ApiError(kind, Code: code));

    private static bool Blank(string value) => string.IsNullOrWhiteSpace(value);

    private static ApiError NotFound() => new(ApiErrorKind.NotFound, Code: "not_found");

    private IEnumerable<RmaCase> Visible() => _cases.Values.Where(c => c.TechnicianId == TechnicianId);

    private bool IsVisible(Guid caseId) => _cases.TryGetValue(caseId, out var c) && c.TechnicianId == TechnicianId;

    private ApiResult<RmaCase> Found(Guid caseId) => IsVisible(caseId) ? ApiResult<RmaCase>.Ok(_cases[caseId]) : ApiResult<RmaCase>.Fail(NotFound());

    private DateTimeOffset Now() => Epoch.AddMinutes(_eventId);

    private ApiError? TakeError()
    {
        var error = NextError;
        NextError = null;
        return error;
    }

    private void Seed(Guid id, long number, string model, string serial, string issue, CaseStage stage, Guid technician)
    {
        var findings = stage is CaseStage.Assessed or CaseStage.Released
            ? AssessmentTextCodec.EncodeFindings([new InspectionFinding("Panel", "Vertical line visible on a white test pattern", FindingResult.Fail)], "Panel column driver fault (synthetic).")
            : stage == CaseStage.Assessing && id == RawTextCaseId ? "Synthetic free text written in Web: right driver reads open circuit." : string.Empty;
        var disposition = stage is CaseStage.Assessed or CaseStage.Released
            ? AssessmentTextCodec.EncodeDisposition(RecommendedDisposition.Swap, "Synthetic note.")
            : id == RawTextCaseId ? "Further checks suggested (free text)" : string.Empty;
        var evidence = stage is CaseStage.Assessed or CaseStage.Released
            ? AssessmentTextCodec.EncodeEvidence(["Reseated the panel cable; fault unchanged (synthetic)"])
            : id == RawTextCaseId ? "Synthetic free text written in Web: multimeter reading noted." : string.Empty;
        _cases[id] = new RmaCase(
            id, number, $"GT-RMA-{number:D6}", IntakeClerkId, Epoch.AddDays(-2), technician, stage, issue, "No visible damage reported (synthetic).",
            findings, disposition, evidence,
            new CustomerProduct(Guid.NewGuid(), $"RET-DEMO-{number:D2}", model, serial),
            stage == CaseStage.Released ? Epoch.AddDays(-1) : null, 1, "\"1\"");
        _events[id] = [new ServiceHistoryEntry(++_eventId, IntakeClerkId, "intake", "Received", null, Epoch.AddDays(-2))];
    }
}
