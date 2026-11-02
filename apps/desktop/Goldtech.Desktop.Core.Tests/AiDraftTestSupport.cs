using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Records every call of the injected accept/save delegate. Optionally holds the save open or fails it.</summary>
internal sealed class SaveRecorder
{
    public List<string> Saved { get; } = [];

    public ApiError? NextError { get; set; }

    public TaskCompletionSource? Gate { get; set; }

    public async Task<ApiError?> SaveAsync(string text, CancellationToken ct)
    {
        Saved.Add(text);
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

    public Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        var pending = new TaskCompletionSource<ApiResult<AiDraftResult>>();
        Pending.Add(pending);
        return pending.Task;
    }

    public static ApiResult<AiDraftResult> Suggest(string text, params string[] warnings) =>
        ApiResult<AiDraftResult>.Ok(new AiDraftResult(AiDraftStatus.Suggested, text, warnings));
}

internal static class AiDraftTestSupport
{
    public static readonly Guid RecordId = new("e5f6a7b8-0000-4000-8000-0000000000c1");

    public static ModuleCapability DemoCapability => ModuleCapability.Demo("Demo clean-up, not an AI model.");

    public static AiDraftEditorViewModel Editor(IAiDraftApi api, SaveRecorder save, string original, ModuleCapability? capability = null) =>
        new(api, capability ?? DemoCapability, AiDraftContext.Worklog(RecordId, original), save.SaveAsync);
}
