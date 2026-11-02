using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// PROPOSED (issue #10), not published. Port for the backend draft endpoint. A call generates a candidate only and writes
/// nothing. Implementations talk to the authenticated Goldtech API; the client never calls a model runtime directly.
/// </summary>
public interface IAiDraftApi
{
    Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct);
}
