using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// The AI documentation seam handed to the ticket workspace: the draft port plus what the client can honestly offer.
/// <c>Create(false, http)</c> is the real adapter; <c>Create(true, null)</c> is the labelled demo (explicit <c>--demo</c> only).
/// Without an HTTP client the capability is unavailable and the port refuses every call; it never falls back to demo content.
/// </summary>
public sealed record AiDraftServices(IAiDraftApi Api, ModuleCapability Capability)
{
    public const string DemoReason = "Demo clean-up of your text, not an AI model and not connected to the Goldtech API.";

    public const string NotConfiguredReason = "API client not configured";

    public static AiDraftServices Create(bool demo, HttpClient? http)
    {
        if (demo)
        {
            return new AiDraftServices(new DemoAiDraftApi(), ModuleCapability.Demo(DemoReason));
        }

        return http is null
            ? new AiDraftServices(new UnavailableAiDraftApi(), ModuleCapability.Unavailable(NotConfiguredReason))
            : new AiDraftServices(new HttpAiDraftApi(http), ModuleCapability.Available());
    }

    /// <summary>Used when AI is not configured at all (for example a workspace built without AI services).</summary>
    public static AiDraftServices None { get; } = new(new UnavailableAiDraftApi(), ModuleCapability.Unavailable(NotConfiguredReason));

    private sealed class UnavailableAiDraftApi : IAiDraftApi
    {
        public Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct) =>
            Task.FromResult(ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Server, Code: "ai_not_configured")));

        public Task<ApiResult<AiProcessing>> GetCapabilityAsync(CancellationToken ct) =>
            Task.FromResult(ApiResult<AiProcessing>.Fail(new ApiError(ApiErrorKind.Server, Code: "ai_not_configured")));
    }
}
