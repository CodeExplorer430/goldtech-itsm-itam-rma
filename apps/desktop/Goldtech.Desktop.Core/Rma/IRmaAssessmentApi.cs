using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Port to the published product-service contract (base <c>/api/v1/product-service-cases</c>): read the cases the server lets
/// the signed-in user see, read one case, its event history and its report data, start the assessment, save it and complete
/// it. The server is the only policy authority. Every write sends the case's quoted ETag as If-Match and an Idempotency-Key.
/// <para>
/// Boundary: there is deliberately no intake, assignment, release, return, dispatch, approval, refund or replacement
/// operation. Those belong to Web staff or happen outside the application (paper signatures, external approvals).
/// </para>
/// </summary>
public interface IRmaAssessmentApi
{
    /// <summary>The cases visible to the user, oldest first, with bounded paging. A technician sees only assigned cases.</summary>
    Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct);

    Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct);

    /// <summary>Immutable event history, oldest first, with bounded paging.</summary>
    Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct);

    /// <summary>Report data built by the server from the persisted case (JSON, not a PDF and not an approval).</summary>
    Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct);

    /// <summary>Assigned to Assessing. Assigned technician only; the server decides.</summary>
    Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct);

    /// <summary>Save findings, disposition and evidence while Assessing. Each save is an immutable event revision.</summary>
    Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText assessment, string etag, string idempotencyKey, CancellationToken ct);

    /// <summary>Assessing to Assessed. The server requires saved findings, disposition and evidence; afterwards the record is closed.</summary>
    Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct);
}
