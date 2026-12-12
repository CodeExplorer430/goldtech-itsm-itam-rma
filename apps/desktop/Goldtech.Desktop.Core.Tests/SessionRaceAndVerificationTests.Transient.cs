using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

public partial class SessionRaceAndVerificationTests
{
    [Fact]
    public async Task ComponentChange_expiry_and_same_user_relogin_during_submit_and_reload_never_deadlocks_IsBusy()
    {
        var session = new SessionState();
        SignIn(session, UserAId, "tok-a1");
        var asset = new InternalAsset(
            new InternalAssetId(Guid.NewGuid()), "GT-TAG-1", "Laptop", "16GB RAM", "Working", "HQ",
            null, UserAId, 1, DateTimeOffset.UtcNow, "\"1\"");
        var api = new GatedComponentChangeApi(asset);
        var root = new AssetRepairViewModel(api, session) { ServiceTagQuery = asset.ServiceTag };

        await root.LookUpCommand.ExecuteAsync(null);
        var form = root.Change!;
        form.InstalledCategory = "SSD";
        form.Slot = "NVMe0";
        Assert.True(form.SubmitCommand.CanExecute(null));

        var submitGate = Gate<InternalAsset>();
        api.SubmitGates.Enqueue(submitGate);
        var submitTask = form.SubmitCommand.ExecuteAsync(null);
        Assert.True(form.IsBusy);

        // Session expires while SubmitAsync is in flight: cancels token, clears IsBusy, keeps input.
        session.ReportExpired();
        Assert.True(Assert.Single(api.SubmitTokens).IsCancellationRequested);
        Assert.False(form.IsBusy);
        Assert.Equal("SSD", form.InstalledCategory);

        // Same user signs back in: form is immediately editable and submittable (no deadlock!).
        SignIn(session, UserAId, "tok-a2");
        Assert.True(form.CanEdit);
        Assert.True(form.SubmitCommand.CanExecute(null));

        // Start a ReloadLatestAsync in the new session while the old SubmitAsync hasn't completed yet.
        var reloadGate = Gate<InternalAsset>();
        api.ReloadGates.Enqueue(reloadGate);
        var reloadTask = form.ReloadLatestCommand.ExecuteAsync(null);
        Assert.True(form.IsBusy);

        // Old SubmitAsync completes with a server error -> must NOT surface error or clear new Reload's IsBusy!
        submitGate.SetResult(ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.Server, "stale-submit")));
        await submitTask;
        Assert.True(form.IsBusy);
        Assert.Null(form.ErrorMessage);

        // Now expire and relogin again while ReloadLatestAsync is in flight.
        session.ReportExpired();
        Assert.True(Assert.Single(api.ReloadTokens).IsCancellationRequested);
        Assert.False(form.IsBusy);

        SignIn(session, UserAId, "tok-a3");
        Assert.True(form.CanEdit);
        Assert.True(form.SubmitCommand.CanExecute(null));

        reloadGate.SetResult(ApiResult<InternalAsset>.Fail(new ApiError(ApiErrorKind.Unauthorized, "stale-reload")));
        await reloadTask;
        Assert.True(session.IsSignedIn);
        Assert.False(session.IsExpired);
        Assert.False(form.IsBusy);
        Assert.Null(form.ErrorMessage);
    }

    [Fact]
    public async Task AiDraftEditor_expiry_and_same_user_relogin_during_Requesting_recovers_to_usable_state()
    {
        var session = new SessionState();
        SignIn(session, DemoTicketApi.TechnicianId, "tok-a1");
        var draftGate = Gate<AiDraftResult>();
        var aiApi = new GatedAiDraftApi(draftGate);
        var ai = new AiDraftServices(aiApi, ModuleCapability.Available());
        var detail = new TicketDetailViewModel(new DemoTicketApi(), session, ai);

        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = "Replaced psu fan; booted once.";
        detail.OpenAiEditorCommand.Execute(null);
        var editor = detail.AiEditor!;
        await editor.ProcessingCheck;

        var requestTask = editor.RequestSuggestionCommand.ExecuteAsync(null);
        Assert.Equal(AiDraftEditorState.Requesting, editor.State);
        Assert.True(editor.IsRequesting);

        // Session expires during Requesting: cancels in-flight draft and restores usable Idle state.
        session.ReportExpired();
        Assert.True(Assert.Single(aiApi.DraftTokens).IsCancellationRequested);
        Assert.Equal(AiDraftEditorState.Idle, editor.State);
        Assert.False(editor.IsRequesting);

        // Same user signs back in: RequestSuggestionCommand is usable again (not stuck in Requesting!).
        SignIn(session, DemoTicketApi.TechnicianId, "tok-a2");
        Assert.True(editor.RequestSuggestionCommand.CanExecute(null));

        // Delayed 401 from the old session arrives -> ignored; new session stays active and editor stays Idle.
        draftGate.SetResult(ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Unauthorized, "stale-ai-401")));
        await requestTask;

        Assert.True(session.IsSignedIn);
        Assert.False(session.IsExpired);
        Assert.Equal(AiDraftEditorState.Idle, editor.State);
        Assert.Null(editor.AiMessage);
    }

    [Fact]
    public async Task AiDraftEditor_delayed_AcceptAsync_after_expiry_and_relogin_never_mutates_or_clears_new_save()
    {
        var session = new SessionState();
        SignIn(session, DemoTicketApi.TechnicianId, "tok-a1");
        var demo = new DemoTicketApi();
        var api = new GatedWorkLogApi(demo);
        var ai = AiDraftServices.Create(demo: true, http: null);
        var detail = new TicketDetailViewModel(api, session, ai);

        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = "Replaced psu fan; booted once.";
        detail.OpenAiEditorCommand.Execute(null);
        var editor = detail.AiEditor!;
        await editor.ProcessingCheck;
        editor.FactsConfirmed = true;

        var accept1Gate = Gate<Ticket>();
        api.WorkLogGates.Enqueue(accept1Gate);
        var accept1 = editor.AcceptCommand.ExecuteAsync(null);
        Assert.True(editor.IsSaving);

        // Expiry clears transient IsSaving while keeping the editor and text open for same-user relogin.
        session.ReportExpired();
        Assert.False(editor.IsSaving);
        Assert.Same(editor, detail.AiEditor);

        // Same user signs back in and starts a new AcceptAsync (held on accept2Gate).
        SignIn(session, DemoTicketApi.TechnicianId, "tok-a2");
        var accept2Gate = Gate<Ticket>();
        api.WorkLogGates.Enqueue(accept2Gate);
        var accept2 = editor.AcceptCommand.ExecuteAsync(null);
        Assert.True(editor.IsSaving);

        // Old accept1 returns a delayed Server error -> must NOT set SaveErrorMessage or clear accept2's IsSaving!
        accept1Gate.SetResult(ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Server, "stale-save")));
        await accept1;

        Assert.True(editor.IsSaving);
        Assert.Null(editor.SaveErrorMessage);
        Assert.NotEqual(AiDraftEditorState.Accepted, editor.State);

        // Now accept2 completes cleanly.
        var current = (await demo.GetDetailAsync(DemoTicketApi.InProgressTicketId, TestContext.Current.CancellationToken)).Value!.Ticket;
        accept2Gate.SetResult(ApiResult<Ticket>.Ok(current with { Version = current.Version + 1, ETag = $"\"{current.Version + 1}\"" }));
        await accept2;

        Assert.False(editor.IsSaving);
        Assert.Equal(AiDraftEditorState.Accepted, editor.State);
        Assert.Null(detail.AiEditor);
    }

    private sealed class GatedComponentChangeApi(InternalAsset asset) : IAssetRepairApi
    {
        public Queue<TaskCompletionSource<ApiResult<InternalAsset>>> SubmitGates { get; } = new();
        public Queue<TaskCompletionSource<ApiResult<InternalAsset>>> ReloadGates { get; } = new();
        public List<CancellationToken> SubmitTokens { get; } = [];
        public List<CancellationToken> ReloadTokens { get; } = [];

        public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? cursor, int limit, CancellationToken ct) =>
            Task.FromResult(ApiResult<AssetListPage>.Ok(new AssetListPage([asset], null)));

        public Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct)
        {
            if (ReloadGates.TryDequeue(out var gate))
            {
                ReloadTokens.Add(ct);
                return gate.Task;
            }

            return Task.FromResult(ApiResult<InternalAsset>.Ok(asset));
        }

        public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct) =>
            Task.FromResult(ApiResult<AssetRecords>.Ok(new AssetRecords([], [], [], [], false)));

        public Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct)
        {
            SubmitTokens.Add(ct);
            return SubmitGates.TryDequeue(out var gate) ? gate.Task : Task.FromResult(ApiResult<InternalAsset>.Ok(asset));
        }
    }

    private sealed class GatedAiDraftApi(TaskCompletionSource<ApiResult<AiDraftResult>> gate) : IAiDraftApi
    {
        public List<CancellationToken> DraftTokens { get; } = [];

        public Task<ApiResult<AiProcessing>> GetCapabilityAsync(CancellationToken ct) =>
            Task.FromResult(ApiResult<AiProcessing>.Ok(new AiProcessing(Enabled: true, External: false, ConsentRequired: false)));

        public Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct)
        {
            DraftTokens.Add(ct);
            return gate.Task;
        }
    }

    private sealed class GatedWorkLogApi(DemoTicketApi inner) : ITicketApi
    {
        public Queue<TaskCompletionSource<ApiResult<Ticket>>> WorkLogGates { get; } = new();

        public Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct) => inner.ListAsync(cursor, limit, ct);
        public Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct) => inner.GetUnassignedAsync(cursor, limit, ct);
        public Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct) => inner.GetDetailAsync(id, ct);
        public Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string idempotencyKey, string? note, CancellationToken ct) => inner.ClaimAsync(id, etag, idempotencyKey, note, ct);
        public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string idempotencyKey, CancellationToken ct) => inner.StartAsync(id, etag, idempotencyKey, ct);
        public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct, DraftOrigin? origin = null) =>
            WorkLogGates.TryDequeue(out var gate) ? gate.Task : inner.AddWorkLogAsync(id, text, etag, idempotencyKey, ct, origin);
        public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct) => inner.SaveFindingsAsync(id, text, etag, idempotencyKey, ct);
        public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string idempotencyKey, string? pendingReason, string? pendingNote, CancellationToken ct) => inner.SetPendingAsync(id, etag, idempotencyKey, pendingReason, pendingNote, ct);
        public Task<ApiResult<Ticket>> SaveDiagnosisAsync(Guid id, string diagnosis, string evidence, string etag, string idempotencyKey, CancellationToken ct, string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved) => inner.SaveDiagnosisAsync(id, diagnosis, evidence, etag, idempotencyKey, ct, causeStatus, outcomeStatus);
        public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string resolutionText, string etag, string idempotencyKey, CancellationToken ct) => inner.ResolveAsync(id, resolutionText, etag, idempotencyKey, ct);
    }
}
