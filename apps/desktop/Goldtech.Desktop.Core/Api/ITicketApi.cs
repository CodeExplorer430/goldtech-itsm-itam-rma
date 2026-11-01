using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Port to the ASP.NET Core API (the sole policy authority). Shape follows the proposed contract in
/// docs/api/api-contract.md and apps/desktop/docs/contract-requests.md; replace the implementation with a
/// client generated from reviewed OpenAPI once published. Write methods take the ticket version (If-Match).
/// </summary>
public interface ITicketApi
{
    Task<ApiResult<IReadOnlyList<TicketSummary>>> ListAsync(TicketQuery query, CancellationToken ct);

    Task<ApiResult<TicketDetail>> GetAsync(string id, CancellationToken ct);

    Task<ApiResult<TicketDetail>> AddWorkLogAsync(string id, string text, string version, string idempotencyKey, CancellationToken ct);

    Task<ApiResult<TicketDetail>> SaveDiagnosisAsync(string id, string findings, string verifiedDiagnosis, string version, CancellationToken ct);

    Task<ApiResult<TicketDetail>> TransitionAsync(string id, TicketStatus target, string? resolutionSummary, string version, string idempotencyKey, CancellationToken ct);
}
