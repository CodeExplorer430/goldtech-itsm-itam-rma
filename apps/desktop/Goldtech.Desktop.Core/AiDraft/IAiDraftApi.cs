using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// Port for <c>POST /api/v1/ai/document-drafts</c> (pinned contract). A call generates a candidate only and writes nothing.
/// Implementations talk to the authenticated Goldtech API; the client never calls a model runtime directly. Failures are
/// returned as <see cref="ApiError"/>; only a caller-requested cancellation throws.
/// </summary>
public interface IAiDraftApi
{
    Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct);

    /// <summary>Where a draft request would be processed. A failure means "unknown", which callers treat as external.</summary>
    Task<ApiResult<AiProcessing>> GetCapabilityAsync(CancellationToken ct);
}
