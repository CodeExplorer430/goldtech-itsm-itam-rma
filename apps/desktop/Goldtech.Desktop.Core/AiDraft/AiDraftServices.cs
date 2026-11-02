using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>What the ticket workspace needs to host the AI editor: the port and the honest capability for it.</summary>
public sealed record AiDraftServices(IAiDraftApi Api, ModuleCapability Capability)
{
    public const string UnavailableReason = "The backend has not published the AI draft endpoint yet (contract request: issue 10). Manual editing is unaffected.";

    public const string DemoReason = "DEMO: deterministic reworder on synthetic text, not a model and not connected to the Goldtech API.";

    public static AiDraftServices Create(bool demo) =>
        demo
            ? new AiDraftServices(new DemoAiDraftApi(), ModuleCapability.Demo(DemoReason))
            : new AiDraftServices(new UnavailableAiDraftApi(), ModuleCapability.Unavailable(UnavailableReason));
}

/// <summary>Port used while the capability is unavailable. The editor never calls it; if something does, it fails loudly.</summary>
public sealed class UnavailableAiDraftApi : IAiDraftApi
{
    public Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct) =>
        Task.FromResult(ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "ai_unavailable")));
}
