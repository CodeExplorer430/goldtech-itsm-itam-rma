using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// DEMO / TEST ONLY. In-memory implementation of the PROPOSED (issue #9) RMA port with synthetic fixtures. It mimics the
/// expected server rules (ETag 412, idempotent replay, completion gate, read-only completed records, 403 for a case owned
/// by another technician) and is NOT evidence of backend behavior. All names, serials and references are invented.
/// </summary>
public sealed class DemoRmaAssessmentApi : IRmaAssessmentApi
{
    public static readonly Guid OpenCaseId = new("e1000000-0000-4000-8000-0000000000c1");
    public static readonly Guid CompletedCaseId = new("e2000000-0000-4000-8000-0000000000c2");
    public static readonly Guid OtherTechnicianCaseId = new("e3000000-0000-4000-8000-0000000000c3");

    private static readonly Guid TechnicianId = DemoTicketApi.TechnicianId;
    private static readonly Guid OtherTechnicianId = new("d4e5f6a7-0000-4000-8000-0000000000a9");
    private static readonly Guid IntakeClerkId = new("00000000-0000-0000-0000-0000000000b7");
    private static readonly DateTimeOffset Epoch = new(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly object _gate = new();
    private readonly Dictionary<Guid, RmaAssessment> _cases = [];
    private readonly Dictionary<Guid, Guid> _owner = [];
    private readonly Dictionary<string, (string Signature, RmaAssessment Result)> _replay = [];
    private long _eventId;

    public DemoRmaAssessmentApi()
    {
        Seed(OpenCaseId, "RMA-DEMO-0001", "Example wireless mouse M-100 (synthetic)", "SYN-MSE-000001", "Left button registers double clicks intermittently.", ["Unit", "USB receiver"], AssessmentStage.Open, TechnicianId);
        Seed(CompletedCaseId, "RMA-DEMO-0002", "Example monitor D-24 (synthetic)", "SYN-MON-000002", "Panel shows a vertical line.", ["Unit", "Stand", "Power cable"], AssessmentStage.Completed, TechnicianId);
        Seed(OtherTechnicianCaseId, "RMA-DEMO-0003", "Example keyboard K-7 (synthetic)", "SYN-KBD-000003", "Several keys unresponsive.", ["Unit"], AssessmentStage.Open, OtherTechnicianId);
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

    public Task<ApiResult<IReadOnlyList<RmaCaseSummary>>> FindCasesAsync(string query, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return Task.FromResult(ApiResult<IReadOnlyList<RmaCaseSummary>>.Fail(error));
            }

            var q = query.Trim();
            IReadOnlyList<RmaCaseSummary> hits = q.Length == 0
                ? []
                : _cases.Values
                    .Where(c => c.Reference.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Product.SerialNumber.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(c => c.Reference, StringComparer.Ordinal)
                    .Select(c => new RmaCaseSummary(c.CaseId, c.Reference, c.Product.ProductModel, c.Product.SerialNumber, c.Stage))
                    .ToList();
            return Task.FromResult(ApiResult<IReadOnlyList<RmaCaseSummary>>.Ok(hits));
        }
    }

    public async Task<ApiResult<RmaAssessment>> GetAssessmentAsync(Guid caseId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ReadGates.TryGetValue(caseId, out var gate))
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return ApiResult<RmaAssessment>.Fail(error);
            }

            return _cases.TryGetValue(caseId, out var found)
                ? ApiResult<RmaAssessment>.Ok(found)
                : ApiResult<RmaAssessment>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));
        }
    }

    public Task<ApiResult<RmaAssessment>> SaveDraftAsync(Guid caseId, AssessmentDraft draft, string etag, string key, CancellationToken ct) =>
        WriteAsync(caseId, "draft", draft.Signature(), etag, key, ct, current =>
        {
            if (draft.RecommendationNotes.Length > AssessmentDraft.MaxNotesLength || draft.Findings.Any(f => string.IsNullOrWhiteSpace(f.Area) || string.IsNullOrWhiteSpace(f.Observation)))
            {
                return (null, new ApiError(ApiErrorKind.Validation, Code: "validation_failed"));
            }

            var recommendation = draft.Disposition is { } d ? new DispositionRecommendation(d, draft.RecommendationNotes, TechnicianId, Now()) : null;
            return (current with { Findings = [.. draft.Findings], Diagnosis = draft.Diagnosis, Recommendation = recommendation }, null);
        }, "assessment_draft_saved", null);

    public Task<ApiResult<RmaAssessment>> AddRepairActionAsync(Guid caseId, RepairActionInput action, string etag, string key, CancellationToken ct) =>
        WriteAsync(caseId, "repair", $"{action.Description}\n{action.PartsUsed}\n{action.MinutesSpent}", etag, key, ct, current =>
        {
            if (string.IsNullOrWhiteSpace(action.Description) || action.MinutesSpent < 0)
            {
                return (null, new ApiError(ApiErrorKind.Validation, Code: "validation_failed"));
            }

            var entry = new RepairAction(++_eventId, TechnicianId, action.Description, action.PartsUsed, action.MinutesSpent, Now());
            return (current with { RepairActions = [.. current.RepairActions, entry] }, null);
        }, "repair_action_recorded", action.Description);

    public Task<ApiResult<RmaAssessment>> CompleteEvaluationAsync(Guid caseId, string etag, string key, CancellationToken ct) =>
        WriteAsync(caseId, "complete", string.Empty, etag, key, ct, current =>
            current.Findings.Count == 0 || string.IsNullOrWhiteSpace(current.Diagnosis) || current.Recommendation is null
                ? (null, new ApiError(ApiErrorKind.Rejected, Code: "assessment_incomplete"))
                : (current with { Stage = AssessmentStage.Completed }, null), "technical_evaluation_completed", null);

    private async Task<ApiResult<RmaAssessment>> WriteAsync(
        Guid caseId, string op, string payload, string etag, string key, CancellationToken ct,
        Func<RmaAssessment, (RmaAssessment? Changed, ApiError? Error)> change, string historyAction, string? historySummary)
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
                return ApiResult<RmaAssessment>.Fail(error);
            }

            if (!_cases.TryGetValue(caseId, out var current))
            {
                return ApiResult<RmaAssessment>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));
            }

            if (_owner[caseId] != TechnicianId)
            {
                return ApiResult<RmaAssessment>.Fail(new ApiError(ApiErrorKind.Forbidden, Code: "forbidden"));
            }

            var signature = $"{op}|{caseId}|{etag}|{payload}";
            if (_replay.TryGetValue(key, out var prior))
            {
                return prior.Signature == signature
                    ? ApiResult<RmaAssessment>.Ok(prior.Result)
                    : ApiResult<RmaAssessment>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "idempotency_conflict"));
            }

            if (etag != current.ETag)
            {
                return ApiResult<RmaAssessment>.Fail(new ApiError(ApiErrorKind.StaleVersion, Code: "stale_version"));
            }

            if (current.IsCompleted)
            {
                return ApiResult<RmaAssessment>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "evaluation_completed"));
            }

            var (changed, rejected) = change(current);
            if (rejected is not null)
            {
                return ApiResult<RmaAssessment>.Fail(rejected);
            }

            WriteCount++;
            var history = new ServiceHistoryEntry(++_eventId, TechnicianId, historyAction, historySummary, Now());
            var updated = changed! with { History = [.. current.History, history], Version = current.Version + 1, ETag = $"\"{current.Version + 1}\"" };
            _cases[caseId] = updated;
            _replay[key] = (signature, updated);
            return ApiResult<RmaAssessment>.Ok(updated);
        }
    }

    private DateTimeOffset Now() => Epoch.AddMinutes(_eventId);

    private ApiError? TakeError()
    {
        var error = NextError;
        NextError = null;
        return error;
    }

    private void Seed(Guid id, string reference, string model, string serial, string defect, string[] contents, AssessmentStage stage, Guid owner)
    {
        var product = new CustomerProductRegistration($"RET-DEMO-{reference[^2..]}", model, serial, defect, contents, Epoch.AddDays(-2));
        var history = new List<ServiceHistoryEntry> { new(++_eventId, IntakeClerkId, "registered_by_web_intake", null, Epoch.AddDays(-2)) };
        var completed = stage == AssessmentStage.Completed;
        _cases[id] = new RmaAssessment(
            id,
            reference,
            product,
            stage,
            completed ? [new InspectionFinding("Panel", "Vertical line visible on a white test pattern", FindingResult.Fail)] : [],
            completed ? "Panel column driver fault (synthetic)." : string.Empty,
            completed ? new DispositionRecommendation(RecommendedDisposition.Swap, "Synthetic note.", owner, Epoch.AddDays(-1)) : null,
            [],
            history,
            1,
            "\"1\"");
        _owner[id] = owner;
    }
}
