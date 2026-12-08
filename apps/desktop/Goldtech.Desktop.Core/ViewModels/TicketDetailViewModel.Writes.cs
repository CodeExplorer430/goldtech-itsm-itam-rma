using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>The workspace's writes: the ticket commands, the AI editor's accept path and the one guarded write they share.</summary>
public sealed partial class TicketDetailViewModel
{
    // Writes that got no usable answer, by operation. The server looks the Idempotency-Key up before it checks If-Match or the
    // ticket's state, so while the content is unchanged a retry is the exact first request, even after a reload: it replays a
    // write that landed and answers 412 for one that never did.
    private readonly Dictionary<string, (string Payload, string ETag, string Key)> _unanswered = [];

    [RelayCommand(CanExecute = nameof(CanStart), AllowConcurrentExecutions = true)]
    private Task StartAsync() =>
        !CanStart ? Task.CompletedTask : WriteAsync("start", string.Empty, (etag, key) => _api.StartAsync(Current!.Id, etag, key, default), () => { });

    private bool CanSaveFindings() => CanDocument && IsFindingsDirty && !string.IsNullOrWhiteSpace(Findings);

    [RelayCommand(CanExecute = nameof(CanSaveFindings), AllowConcurrentExecutions = true)]
    private Task SaveFindingsAsync() =>
        !CanSaveFindings() ? Task.CompletedTask : WriteAsync("findings", Findings, (etag, key) => _api.SaveFindingsAsync(Current!.Id, Findings, etag, key, default), () => { });

    private bool CanSaveDiagnosis() => CanDocument && !string.IsNullOrWhiteSpace(DiagnosisText) && !string.IsNullOrWhiteSpace(EvidenceText);

    [RelayCommand(CanExecute = nameof(CanSaveDiagnosis), AllowConcurrentExecutions = true)]
    private Task SaveDiagnosisAsync() =>
        !CanSaveDiagnosis()
            ? Task.CompletedTask
            : WriteAsync("diagnosis", DiagnosisText + "\u001f" + EvidenceText, (etag, key) => _api.SaveDiagnosisAsync(Current!.Id, DiagnosisText, EvidenceText, etag, key, default), () => DiagnosisText = EvidenceText = string.Empty);

    private bool CanAddWorkLog() => CanDocument && !string.IsNullOrWhiteSpace(NewWorkLog);

    [RelayCommand(CanExecute = nameof(CanAddWorkLog), AllowConcurrentExecutions = true)]
    private Task AddWorkLogAsync() =>
        !CanAddWorkLog() ? Task.CompletedTask : WriteAsync("worklogs", NewWorkLog, (etag, key) => _api.AddWorkLogAsync(Current!.Id, NewWorkLog, etag, key, default), () => NewWorkLog = string.Empty);

    private bool CanResolve() => CanDocument && ResolveBlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanResolve), AllowConcurrentExecutions = true)]
    private Task ResolveAsync() =>
        !CanResolve() ? Task.CompletedTask : WriteAsync("resolve", ResolutionText, (etag, key) => _api.ResolveAsync(Current!.Id, ResolutionText, etag, key, default), () => ResolutionText = string.Empty);

    /// <summary>Opens the AI editor on the work-log note being typed. Nothing is sent until the user asks for a suggestion.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenAiEditor))]
    private void OpenAiEditor()
    {
        if (!CanOpenAiEditor)
        {
            return;
        }

        var editor = new AiDraftEditorViewModel(_ai.Api, _ai.Capability, AiDraftContext.Worklog(Current!.Id, NewWorkLog, Current.Version), SaveDraftAsync);
        editor.Finished += OnEditorFinished;
        editor.PropertyChanged += OnEditorPropertyChanged;
        AiEditor = editor;
    }

    /// <summary>
    /// The editor's accept delegate: the ordinary work-log write with the draft origin. Returns null when saved. Because it
    /// runs the same guarded write as a manual save, a stale version, a repeated request and a busy state behave identically.
    /// </summary>
    private Task<ApiError?> SaveDraftAsync(string text, DraftOrigin? origin, CancellationToken cancellationToken)
    {
        var editor = AiEditor;
        if (!_session.IsSignedIn)
        {
            return Task.FromResult<ApiError?>(new ApiError(ApiErrorKind.Unauthorized));
        }

        if (Current is not { } ticket || !IsAssignedTechnician || ticket.Status != TicketStatus.InProgress || string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult<ApiError?>(new ApiError(ApiErrorKind.Rejected, Code: "invalid_transition"));
        }

        if (IsReadOnly)
        {
            return Task.FromResult<ApiError?>(new ApiError(ApiErrorKind.Forbidden));
        }

        return WriteAsync(
            "worklogs",
            WorkLogPayload(text, origin),
            (etag, key) => _api.AddWorkLogAsync(ticket.Id, text, etag, key, default, origin),
            () =>
            {
                if (editor is not null && NewWorkLog == editor.OriginalText)
                {
                    NewWorkLog = string.Empty;
                }
            });
    }

    /// <summary>Idempotency payload: the same text with a different (or no) draft origin is a different submission.</summary>
    private static string WorkLogPayload(string text, DraftOrigin? origin) =>
        origin is null ? text : $"draft\u001f{origin.ReviewAccepted}\u001f{origin.SourceText}\u001f{text}";

    private void OnEditorFinished(object? sender, AiDraftOutcome outcome) => CloseAiEditor();

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AiDraftEditorViewModel.SessionExpired) && AiEditor is { SessionExpired: true })
        {
            _session.ReportExpired();
        }

        if (e.PropertyName == nameof(AiDraftEditorViewModel.NeedsRecordReload) && AiEditor is { NeedsRecordReload: true })
        {
            // The server says the ticket moved on: surface the same Reload affordance as a stale save. Nothing is retried.
            HasConflict = true;
            ErrorMessage = AiDraftMessages.TicketChanged;
        }
    }

    private void CloseAiEditor()
    {
        if (AiEditor is not { } editor)
        {
            return;
        }

        editor.Finished -= OnEditorFinished;
        editor.PropertyChanged -= OnEditorPropertyChanged;
        editor.Abandon();
        AiEditor = null;
    }

    /// <summary>
    /// One guarded write: busy flag blocks duplicate submits; the idempotency key is reused only for an identical retry;
    /// on success the ticket is re-read (history, diagnosis, new ETag); on any failure the user's input is kept.
    /// Returns null only when the write itself succeeded (a failed follow-up refresh is reported separately).
    /// </summary>
    private async Task<ApiError?> WriteAsync(string operation, string payload, Func<string, string, Task<ApiResult<Ticket>>> call, Action clearInput)
    {
        var ticket = Current!;
        var workspace = _workspace.Token;
        var (etag, key) = _unanswered.TryGetValue(operation, out var sent) && sent.Payload == payload
            ? (sent.ETag, sent.Key)
            : (ticket.ETag, _keys.KeyFor(operation, ticket.ETag, payload));
        var ran = false;
        var succeeded = false;
        ApiError? writeError = null;
        await RunAsync(
            async () =>
            {
                ran = true;
                IsWriting = true;
                var written = await call(etag, key).ConfigureAwait(true);
                if (!written.IsSuccess)
                {
                    writeError = written.Error!.ForWrite();
                    workspace.ThrowIfCancellationRequested();
                    Remember(operation, writeError, (payload, etag, key));
                    return ApiResult<TicketDetail>.Fail(writeError);
                }

                succeeded = true;
                workspace.ThrowIfCancellationRequested(); // cleared meanwhile: the keys and input are no longer this write's
                _unanswered.Remove(operation);
                _keys.Reset();
                clearInput();
                return await _api.GetDetailAsync(ticket.Id, workspace).ConfigureAwait(true);
            },
            detail =>
            {
                if (Current?.Id == detail.Ticket.Id)
                {
                    Apply(detail, keepEdits: operation != "findings"); // other saves must not discard typed findings
                }
            }).ConfigureAwait(true);
        if (ran && !workspace.IsCancellationRequested)
        {
            IsWriting = false;
        }

        if (succeeded && ErrorMessage is not null && !workspace.IsCancellationRequested)
        {
            ErrorMessage = "Saved, but refreshing the ticket failed. Reload to see the latest state. " + ErrorMessage;
        }

        if (succeeded)
        {
            return null;
        }

        return writeError ?? new ApiError(ApiErrorKind.Rejected, Code: ran ? "not_saved" : "busy");
    }

    private void Remember(string operation, ApiError error, (string Payload, string ETag, string Key) sent)
    {
        if (error.Code == ApiError.OutcomeUnknownCode)
        {
            _unanswered[operation] = sent;
        }
        else if (error.Kind is ApiErrorKind.StaleVersion or ApiErrorKind.Rejected or ApiErrorKind.Validation)
        {
            _unanswered.Remove(operation); // answered: the first request was never recorded
        }
    }

    private async Task RunAsync(Func<Task<ApiResult<TicketDetail>>> call, Action<TicketDetail> onSuccess)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        var workspace = _workspace.Token;
        try
        {
            var result = await call().ConfigureAwait(true);
            if (!workspace.IsCancellationRequested)
            {
                HandleResult(result, onSuccess);
            }
        }
        catch (OperationCanceledException)
        {
            if (!workspace.IsCancellationRequested)
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (!workspace.IsCancellationRequested)
            {
                IsBusy = false;
            }
        }
    }

    private void HandleResult(ApiResult<TicketDetail> result, Action<TicketDetail> onSuccess)
    {
        if (result.IsSuccess)
        {
            ErrorMessage = null;
            HasConflict = false;
            onSuccess(result.Value!);
            return;
        }

        ErrorMessage = result.Error!.UserMessage;
        if (result.Error.Code == ApiError.OutcomeUnknownCode || result.Error.IsMissingPrecondition)
        {
            HasConflict = true; // offers "Reload latest"
        }

        switch (result.Error.Kind)
        {
            case ApiErrorKind.Unauthorized:
                _session.ReportExpired();
                break;
            case ApiErrorKind.Forbidden:
                IsReadOnly = true;
                break;
            case ApiErrorKind.StaleVersion:
                HasConflict = true;
                break;
        }
    }
}
