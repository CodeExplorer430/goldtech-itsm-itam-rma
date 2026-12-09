using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Records every call of the injected accept/save delegate. Optionally holds the save open or fails it.</summary>
internal sealed class SaveRecorder
{
    public List<string> Saved { get; } = [];

    /// <summary>The draft origin passed with each save (null = not an accepted AI draft), parallel to <see cref="Saved"/>.</summary>
    public List<DraftOrigin?> Origins { get; } = [];

    public ApiError? NextError { get; set; }

    public TaskCompletionSource? Gate { get; set; }

    public async Task<ApiError?> SaveAsync(string text, DraftOrigin? origin, CancellationToken ct)
    {
        Saved.Add(text);
        Origins.Add(origin);
        if (Gate is { } gate)
        {
            await gate.Task.WaitAsync(ct);
        }

        var error = NextError;
        NextError = null;
        return error;
    }
}

/// <summary>Draft port whose responses the test completes by hand. It ignores cancellation, like a slow server would.</summary>
internal sealed class ScriptedAiDraftApi : IAiDraftApi
{
    public List<AiDraftRequest> Requests { get; } = [];

    public List<TaskCompletionSource<ApiResult<AiDraftResult>>> Pending { get; } = [];

    /// <summary>What the capability call answers. Local by default so tests about other behaviour need no consent.</summary>
    public Task<ApiResult<AiProcessing>> Processing { get; set; } = Answer(external: false);

    public static Task<ApiResult<AiProcessing>> Answer(bool external, bool enabled = true, bool? consentRequired = null) =>
        Task.FromResult(ApiResult<AiProcessing>.Ok(new AiProcessing(enabled, external, consentRequired ?? external)));

    public Task<ApiResult<AiProcessing>> GetCapabilityAsync(CancellationToken ct) => Processing;

    public Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        var pending = new TaskCompletionSource<ApiResult<AiDraftResult>>();
        Pending.Add(pending);
        return pending.Task;
    }

    public static ApiResult<AiDraftResult> Suggest(string text, params string[] warnings) =>
        ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, text, warnings));

    /// <summary>A suggestion with the server's echo of the original note, as the real endpoint returns it.</summary>
    public static ApiResult<AiDraftResult> SuggestFrom(string echoedSource, string text, long? version = null) =>
        ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, text, [], true, echoedSource, version));
}

internal static class AiDraftTestSupport
{
    public static readonly Guid RecordId = new("e5f6a7b8-0000-4000-8000-0000000000c1");

    public static ModuleCapability DemoCapability => ModuleCapability.Demo("Demo clean-up, not an AI model.");

    public static AiDraftEditorViewModel Editor(IAiDraftApi api, SaveRecorder save, string original, ModuleCapability? capability = null) =>
        new(api, capability ?? DemoCapability, AiDraftContext.Worklog(RecordId, original), save.SaveAsync);
}
