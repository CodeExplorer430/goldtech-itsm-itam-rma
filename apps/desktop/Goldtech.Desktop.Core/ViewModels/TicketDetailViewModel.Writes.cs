using System.ComponentModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>The workspace's writes: the ticket commands, the AI editor's accept path and the one guarded write they share.</summary>
public sealed partial class TicketDetailViewModel
{
    // Writes that got no usable answer. The server looks the Idempotency-Key up before it checks If-Match or the ticket's
    // state, so a repeat is the exact first request. It is kept only while no newer history entry shows it: after that, a
    // replay would report success for work that was not recorded again.
    private readonly Dictionary<(string Operation, string Payload), Sent> _unanswered = [];

    // Unanswered writes whose input was emptied or discarded: never sent again, only looked for in the history.
    private readonly List<(string Operation, Sent Sent)> _detached = [];

    /// <summary>True after a save whose follow-up read failed: the loaded history and version are behind the server's.</summary>
    private bool _stale;

    /// <param name="After">Newest history entry known when first sent.</param>
    /// <param name="Shows">Whether a history entry's text is this write.</param>
    /// <param name="Shown">Clears the input that is still waiting for it.</param>
    private sealed record Sent(string ETag, string Key, long After, Func<string?, bool> Shows, Action Shown);

    private static readonly JsonSerializerOptions AuditJsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed record DiagnosisAudit(string? Text, string? Evidence, string? CauseStatus = null, string? OutcomeStatus = null);

    private sealed record PendingAudit(string? pendingReason, string? pendingNote);

    partial void OnFindingsChanged(string value) => DetachIfEmptied(value, "findings");

    partial void OnDiagnosisTextChanged(string value) => DetachIfEmptied(value, "diagnosis");

    partial void OnEvidenceTextChanged(string value) => DetachIfEmptied(value, "diagnosis");

    partial void OnPendingReasonChanged(string? value)
    {
        if (value is null)
        {
            PendingNote = string.Empty;
        }
    }

    partial void OnNewWorkLogChanged(string value) => DetachIfEmptied(value, HistoryEntry.WorkLogAction);

    partial void OnResolutionTextChanged(string value) => DetachIfEmptied(value, "resolve");

    private void DetachIfEmptied(string value, string operation)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Detach(o => o == operation);
        }
    }

    /// <summary>What is typed from here on is new work, even if it reads the same: both key caches forget the old attempt.</summary>
    private void Detach(Func<string, bool> operations)
    {
        foreach (var request in _unanswered.Keys.Where(r => operations(r.Operation)).ToList())
        {
            // Sent on a version since used up, it was never applied: looking for it would find a later identical entry.
            if (_unanswered[request].ETag == Current?.ETag)
            {
                _detached.Add((request.Operation, _unanswered[request] with { Shown = () => { } })); // never clears newer input
            }

            _unanswered.Remove(request);
        }

        _keys.Reset();
    }

    [RelayCommand(CanExecute = nameof(CanStart), AllowConcurrentExecutions = true)]
    private Task StartAsync() =>
        !CanStart ? Task.CompletedTask : WriteAsync("start", string.Empty, _ => true, (etag, key, ct) => _api.StartAsync(Current!.Id, etag, key, ct), () => { });

    private bool CanSaveFindings() => CanDocument && IsFindingsDirty && !string.IsNullOrWhiteSpace(Findings);

    [RelayCommand(CanExecute = nameof(CanSaveFindings), AllowConcurrentExecutions = true)]
    private Task SaveFindingsAsync()
    {
        if (!CanSaveFindings())
        {
            return Task.CompletedTask;
        }

        var text = Findings;
        return WriteAsync("findings", text, t => t == text, (etag, key, ct) => _api.SaveFindingsAsync(Current!.Id, text, etag, key, ct), () => { },
            shown: () => Findings = Findings == text ? Current!.Findings : Findings);
    }

    private bool CanSavePending() => CanDocument && IsPendingDirty && PendingNote.Length <= 1000;

    [RelayCommand(CanExecute = nameof(CanSavePending), AllowConcurrentExecutions = true)]
    private Task SavePendingAsync()
    {
        if (!CanSavePending())
        {
            return Task.CompletedTask;
        }

        var reason = PendingReason;
        var note = reason is null || string.IsNullOrWhiteSpace(PendingNote) ? null : PendingNote.Trim();
        var payload = $"{reason ?? string.Empty}\u001f{note ?? string.Empty}";
        return WriteAsync(
            "pending",
            payload,
            t => IsPending(t, reason, note),
            (etag, key, ct) => _api.SetPendingAsync(Current!.Id, etag, key, reason, note, ct),
            () => { },
            shown: () =>
            {
                if (PendingReason == reason && (PendingReason is null ? string.Empty : PendingNote.Trim()) == (note ?? string.Empty))
                {
                    PendingReason = Current!.PendingReason;
                    PendingNote = Current.PendingNote ?? string.Empty;
                }
            });
    }

    private static bool IsPending(string? json, string? reason, string? note)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            return JsonSerializer.Deserialize<PendingAudit>(json, AuditJsonOptions) is { } record
                && record.pendingReason == reason
                && record.pendingNote == note;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool CanSaveDiagnosis() =>
        CanDocument
        && CauseStatus is not null && TicketPresentation.CauseStatuses.Contains(CauseStatus)
        && OutcomeStatus is not null && TicketPresentation.OutcomeStatuses.Contains(OutcomeStatus)
        && !string.IsNullOrWhiteSpace(DiagnosisText)
        && !string.IsNullOrWhiteSpace(EvidenceText);

    [RelayCommand(CanExecute = nameof(CanSaveDiagnosis), AllowConcurrentExecutions = true)]
    private Task SaveDiagnosisAsync()
    {
        if (!CanSaveDiagnosis())
        {
            return Task.CompletedTask;
        }

        var (diagnosis, evidence, cause, outcome) = (DiagnosisText, EvidenceText, CauseStatus!, OutcomeStatus!);
        var payload = $"{diagnosis}\u001f{evidence}\u001f{cause}\u001f{outcome}";
        return WriteAsync(
            "diagnosis",
            payload,
            t => IsDiagnosis(t, diagnosis, evidence, cause, outcome),
            (etag, key, ct) => _api.SaveDiagnosisAsync(Current!.Id, diagnosis, evidence, etag, key, ct, cause, outcome),
            () =>
            {
                if (DiagnosisText == diagnosis && EvidenceText == evidence && CauseStatus == cause && OutcomeStatus == outcome)
                {
                    DiagnosisText = EvidenceText = string.Empty;
                    CauseStatus = null;
                    OutcomeStatus = null;
                }
            });
    }

    /// <summary>The server's history keeps a diagnosis as its serialized record, so text, evidence, cause and outcome can be compared.</summary>
    private static bool IsDiagnosis(string? json, string diagnosis, string evidence, string causeStatus, string outcomeStatus)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            return JsonSerializer.Deserialize<DiagnosisAudit>(json, AuditJsonOptions) is { } record
                && record.Text == diagnosis
                && record.Evidence == evidence
                && record.CauseStatus == causeStatus
                && record.OutcomeStatus == outcomeStatus;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool CanAddWorkLog() => CanDocument && !string.IsNullOrWhiteSpace(NewWorkLog);

    [RelayCommand(CanExecute = nameof(CanAddWorkLog), AllowConcurrentExecutions = true)]
    private Task AddWorkLogAsync()
    {
        if (!CanAddWorkLog())
        {
            return Task.CompletedTask;
        }

        var text = NewWorkLog;
        return WriteAsync("worklogs", text, t => t == text, (etag, key, ct) => _api.AddWorkLogAsync(Current!.Id, text, etag, key, ct),
            () => NewWorkLog = NewWorkLog == text ? string.Empty : NewWorkLog);
    }

    private bool CanResolve() => CanDocument && ResolveBlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanResolve), AllowConcurrentExecutions = true)]
    private Task ResolveAsync()
    {
        if (!CanResolve())
        {
            return Task.CompletedTask;
        }

        var text = ResolutionText;
        return WriteAsync("resolve", text, t => t == text, (etag, key, ct) => _api.ResolveAsync(Current!.Id, text, etag, key, ct),
            () => ResolutionText = ResolutionText == text ? string.Empty : ResolutionText);
    }

    /// <summary>Opens the AI editor on the work-log note being typed. Nothing is sent until the user asks for a suggestion.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenAiEditor))]
    private void OpenAiEditor()
    {
        if (!CanOpenAiEditor)
        {
            return;
        }

        var editor = new AiDraftEditorViewModel(_ai.Api, _ai.Capability, AiDraftContext.Worklog(Current!.Id, NewWorkLog, Current.Version), SaveDraftAsync, _session);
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

        void ClearNote()
        {
            if (editor is not null && NewWorkLog == editor.OriginalText)
            {
                NewWorkLog = string.Empty;
            }
        }

        return WriteAsync(
            "worklogs",
            WorkLogPayload(text, origin),
            t => t == text,
            (etag, key, ct) => _api.AddWorkLogAsync(ticket.Id, text, etag, key, ct, origin),
            ClearNote,
            shown: () =>
            {
                ClearNote();
                if (AiEditor == editor && editor?.WorkingText == text)
                {
                    CloseAiEditor(); // accepting it again would record it twice
                }
            });
    }

    /// <summary>Idempotency payload: the same text with a different (or no) draft origin is a different submission.</summary>
    private static string WorkLogPayload(string text, DraftOrigin? origin) =>
        origin is null ? text : $"draft\u001f{origin.ReviewAccepted}\u001f{origin.SourceText}\u001f{text}";

    private void OnEditorFinished(object? sender, AiDraftOutcome outcome) => CloseAiEditor();

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AiDraftEditorViewModel.SessionExpired) && AiEditor is { SessionExpired: true, SessionExpiredGeneration: { } gen })
        {
            _session.ReportExpiredIfCurrent(gen);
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
    private async Task<ApiError?> WriteAsync(
        string operation, string payload, Func<string?, bool> shows, Func<string, string, CancellationToken, Task<ApiResult<Ticket>>> call, Action clearInput, Action? shown = null)
    {
        var sessionGen = _session.Generation;
        if (Current is not { } ticket || !_session.IsCurrentSession(sessionGen))
        {
            return new ApiError(ApiErrorKind.Unauthorized);
        }

        var workspace = _workspace.Token;
        var sessionScope = _sessionScope.Token;
        var request = (operation, payload);
        var repeat = _unanswered.TryGetValue(request, out var first);
        var sent = repeat
            ? first! with { Shown = shown ?? clearInput }
            : new Sent(ticket.ETag, _keys.KeyFor(operation, ticket.ETag, payload), History.Select(h => h.Id).DefaultIfEmpty().Max(), shows, shown ?? clearInput);
        var ran = false;
        var succeeded = false;
        ApiError? writeError = null;
        await RunAsync(
            sessionGen,
            async () =>
            {
                ran = true;
                IsWriting = true;
                var written = await call(sent.ETag, sent.Key, sessionScope).ConfigureAwait(true);
                if (workspace.IsCancellationRequested || !_session.IsCurrentSession(sessionGen))
                {
                    return ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.StaleSession));
                }

                if (!written.IsSuccess)
                {
                    writeError = written.Error!.ForWrite();
                    Remember(request, writeError, sent);
                    return ApiResult<TicketDetail>.Fail(writeError);
                }

                succeeded = true;
                _unanswered.Remove(request);
                _keys.Reset();
                clearInput();
                _detached.RemoveAll(d => d.Sent.ETag == sent.ETag); // this write used up that version: they were never applied
                using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(workspace, sessionScope);
                return await _api.GetDetailAsync(ticket.Id, refreshCts.Token).ConfigureAwait(true);
            },
            detail =>
            {
                if (Current?.Id == detail.Ticket.Id)
                {
                    Apply(detail, keepFindings: operation != "findings", keepPending: operation != "pending");
                    if (repeat && succeeded)
                    {
                        StatusMessage = "Saved. This repeated your earlier unanswered attempt, so it is recorded only once: check the history.";
                    }
                }
            }).ConfigureAwait(true);
        if (ran && !workspace.IsCancellationRequested && _session.Generation == sessionGen)
        {
            IsWriting = false;
        }

        if (succeeded && ErrorMessage is not null && !workspace.IsCancellationRequested && _session.IsCurrentSession(sessionGen))
        {
            _stale = true;
            ErrorMessage = "Saved, but refreshing the ticket failed. Reload to see the latest state. " + ErrorMessage;
        }

        return succeeded ? null : writeError ?? new ApiError(ApiErrorKind.Rejected, Code: ran ? "not_saved" : "busy");
    }

    private void Remember((string, string) request, ApiError error, Sent sent)
    {
        if (error.Code == ApiError.OutcomeUnknownCode)
        {
            if (!_stale)
            {
                _unanswered[request] = sent;
            }
        }
        else if (error.Kind is ApiErrorKind.StaleVersion or ApiErrorKind.Rejected or ApiErrorKind.Validation)
        {
            _unanswered.Remove(request);
        }
    }

    /// <summary>Forgets every unanswered write the history now shows, clears the input waiting for it and says so.</summary>
    // shortcut: HttpTicketApi reads at most 5000 history entries, so a longer ticket is not reconciled and only the
    // "recorded only once" message protects a repeat; page from the newest entry if tickets ever grow that long.
    private void Reconcile()
    {
        bool Recorded(string operation, Sent sent) =>
            History.Any(h => h.Id > sent.After && h.ActorId == _session.User?.Id && h.Action == operation && sent.Shows(h.Text));

        var attached = _unanswered.Where(u => Recorded(u.Key.Operation, u.Value)).ToList();
        var landed = attached.Select(u => (u.Key.Operation, Sent: u.Value)).Concat(_detached.Where(d => Recorded(d.Operation, d.Sent))).ToList();
        foreach (var (request, _) in attached)
        {
            _unanswered.Remove(request);
        }

        _detached.RemoveAll(d => d.Sent.ETag != Current!.ETag || landed.Contains(d));
        if (landed.Count == 0)
        {
            return;
        }

        foreach (var (_, sent) in landed)
        {
            sent.Shown();
        }

        _keys.Reset();
        var what = landed.Select(u => u.Operation switch
        {
            "start" => "start of work",
            HistoryEntry.WorkLogAction => "work log note",
            "pending" => "pending status",
            "resolve" => "resolution",
            var other => other,
        }).Distinct();
        StatusMessage = $"Recorded: your earlier unanswered {string.Join(" and ", what)} is in the history. Enter it again only if you did the work again.";
    }

    private async Task RunAsync(long sessionGen, Func<Task<ApiResult<TicketDetail>>> call, Action<TicketDetail> onSuccess)
    {
        if (IsBusy || !_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        IsBusy = true;
        var workspace = _workspace.Token;
        var sessionScope = _sessionScope.Token;
        try
        {
            var result = await call().ConfigureAwait(true);
            if (!workspace.IsCancellationRequested && _session.IsCurrentSession(sessionGen))
            {
                HandleResult(result, sessionGen, onSuccess);
            }
        }
        catch (OperationCanceledException)
        {
            if (!workspace.IsCancellationRequested && !sessionScope.IsCancellationRequested && _session.IsCurrentSession(sessionGen))
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (!workspace.IsCancellationRequested && _session.Generation == sessionGen)
            {
                IsBusy = false;
            }
        }
    }
}
