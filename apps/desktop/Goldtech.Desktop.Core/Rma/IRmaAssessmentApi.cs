using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// PROPOSED (issue #9), not published. Port to the RMA technical assessment API. No route is assumed and no HTTP adapter
/// exists; only <see cref="DemoRmaAssessmentApi"/> implements it. Every write sends the case's quoted ETag as If-Match and an
/// Idempotency-Key; the server decides authorization, lifecycle and vocabulary.
/// <para>
/// Boundary: there is deliberately no intake, registration, release, return, dispatch, approval, refund or replacement
/// operation. Those belong to Web or happen outside the application (paper signatures, external approvals).
/// </para>
/// </summary>
public interface IRmaAssessmentApi
{
    /// <summary>Look up registered customer product service cases by case reference or product serial (read-only).</summary>
    Task<ApiResult<IReadOnlyList<RmaCaseSummary>>> FindCasesAsync(string query, CancellationToken ct);

    Task<ApiResult<RmaAssessment>> GetAssessmentAsync(Guid caseId, CancellationToken ct);

    /// <summary>Save findings, diagnosis and the disposition recommendation as a draft.</summary>
    Task<ApiResult<RmaAssessment>> SaveDraftAsync(Guid caseId, AssessmentDraft draft, string etag, string idempotencyKey, CancellationToken ct);

    /// <summary>Append one repair/diagnostic action. Entries are never edited or deleted by the client.</summary>
    Task<ApiResult<RmaAssessment>> AddRepairActionAsync(Guid caseId, RepairActionInput action, string etag, string idempotencyKey, CancellationToken ct);

    /// <summary>
    /// Complete the technical evaluation (server-validated). This freezes the technician's record; the disposition stays a
    /// recommendation for the Web RMA custodian.
    /// </summary>
    Task<ApiResult<RmaAssessment>> CompleteEvaluationAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct);
}
