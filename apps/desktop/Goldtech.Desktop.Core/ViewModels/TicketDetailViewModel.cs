using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>
/// Ticket workspace. Keeps the original report, preliminary findings, verified diagnosis, work logs and resolution as
/// separate concepts. Availability flags only shape the UI; the API enforces role, state and diagnosis rules on every write.
/// The optional AI editor (SPEC-005) rewords the work-log note on request; accepting it is this class's ordinary work-log write
/// with the draft origin attached, so ETag, idempotency, conflict and busy handling are exactly those of a manual save.
/// </summary>
public sealed partial class TicketDetailViewModel : ObservableObject
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(Current), nameof(VerifiedDiagnosis), nameof(Findings), nameof(DiagnosisText), nameof(EvidenceText),
        nameof(ResolutionText), nameof(NewWorkLog), nameof(IsBusy), nameof(IsReadOnly), nameof(AiEditor),
    ];

    private readonly ITicketApi _api;
    private readonly SessionState _session;
    private readonly AiDraftServices _ai;
    private readonly IdempotencyKeys _keys = new();
    private CancellationTokenSource? _loadCts;
    private int _epoch;

    /// <param name="ai">AI documentation seam. Null means AI is not configured: the editor is unavailable, never demo.</param>
    public TicketDetailViewModel(ITicketApi api, SessionState session, AiDraftServices? ai = null)
    {
        _api = api;
        _session = session;
        _ai = ai ?? AiDraftServices.None;
    }

    public ObservableCollection<HistoryEntry> History { get; } = [];

    public ObservableCollection<HistoryEntry> WorkLogs { get; } = [];

    [ObservableProperty]
    private Ticket? current;

    [ObservableProperty]
    private Diagnosis? verifiedDiagnosis;

    [ObservableProperty]
    private string findings = string.Empty;

    [ObservableProperty]
    private string diagnosisText = string.Empty;

    [ObservableProperty]
    private string evidenceText = string.Empty;

    [ObservableProperty]
    private string resolutionText = string.Empty;

    [ObservableProperty]
    private string newWorkLog = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool isLoading;

    [ObservableProperty]
    private bool isReadOnly;

    [ObservableProperty]
    private bool hasConflict;

    [ObservableProperty]
    private string? errorMessage;

    /// <summary>The open AI editor for the work-log note, or null. While it is open every other write on the ticket is disabled.</summary>
    [ObservableProperty]
    private AiDraftEditorViewModel? aiEditor;

    public bool HasTicket => Current is not null;

    public bool IsAiEditorOpen => AiEditor is not null;

    public bool IsAiUsable => _ai.Capability.IsUsable;

    /// <summary>Why AI wording help cannot be used (shown next to the entry point), or null when it can.</summary>
    public string? AiUnavailableReason => _ai.Capability.IsUsable ? null : _ai.Capability.Reason;

    public string Title => Current?.Title ?? string.Empty;

    public string ReportedProblem => Current?.Description ?? string.Empty;

    public string StatusText => Current?.StatusText ?? string.Empty;

    public bool IsAssignedTechnician => _session.User is { IsTechnician: true } user && Current?.TechnicianId == user.Id;

    private bool CanWorkIgnoringEditor => HasTicket && IsAssignedTechnician && !IsReadOnly && !IsBusy;

    private bool CanWork => CanWorkIgnoringEditor && !IsAiEditorOpen;

    public bool CanStart => CanWork && Current!.Status == TicketStatus.Assigned;

    public bool CanDocument => CanWork && Current!.Status == TicketStatus.InProgress;

    /// <summary>Anything the technician typed (or an open AI review) that is not saved yet. Opening another ticket would discard it.</summary>
    public bool HasUnsavedInput => Current is not null
        && (IsFindingsDirty || AiEditor is not null || new[] { DiagnosisText, EvidenceText, ResolutionText, NewWorkLog }.Any(t => !string.IsNullOrWhiteSpace(t)));

    public bool IsFindingsDirty => Current is not null && Findings != Current.Findings;

    public bool CanOpenAiEditor => CanDocument && IsAiUsable && !string.IsNullOrWhiteSpace(NewWorkLog);

    public string DiagnosisSummary => VerifiedDiagnosis is { } d
        ? $"Verified {d.At:g} (cycle {d.WorkCycle}): {d.Text}"
        : "No verified diagnosis saved for this work cycle.";

    /// <summary>Why Resolve is unavailable, or null when it can be attempted. Resolution needs a saved verified diagnosis.</summary>
    public string? ResolveBlockedReason
    {
        get
        {
            if (!HasTicket)
            {
                return null;
            }

            if (!IsAssignedTechnician)
            {
                return "Only the assigned technician can resolve this ticket.";
            }

            if (Current!.Status != TicketStatus.InProgress)
            {
                return "Start work (status In progress) before resolving.";
            }

            if (VerifiedDiagnosis is null)
            {
                return "Save a verified diagnosis with evidence before resolving. Findings or work logs alone do not resolve a ticket.";
            }

            if (IsFindingsDirty || !string.IsNullOrWhiteSpace(DiagnosisText) || !string.IsNullOrWhiteSpace(EvidenceText))
            {
                return "Save or clear your unsaved findings/diagnosis edits first.";
            }

            return string.IsNullOrWhiteSpace(ResolutionText) ? "Enter the completed repair / resolution summary." : null;
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is null || !Inputs.Contains(e.PropertyName))
        {
            return;
        }

        foreach (var name in new[]
        {
            nameof(HasTicket), nameof(Title), nameof(ReportedProblem), nameof(StatusText), nameof(IsAssignedTechnician), nameof(CanStart),
            nameof(CanDocument), nameof(IsFindingsDirty), nameof(DiagnosisSummary), nameof(ResolveBlockedReason),
            nameof(IsAiEditorOpen), nameof(CanOpenAiEditor),
        })
        {
            OnPropertyChanged(name);
        }

        OpenAiEditorCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        SaveFindingsCommand.NotifyCanExecuteChanged();
        SaveDiagnosisCommand.NotifyCanExecuteChanged();
        AddWorkLogCommand.NotifyCanExecuteChanged();
        ResolveCommand.NotifyCanExecuteChanged();
    }

    public void Clear()
    {
        _epoch++; // results of calls started before this point must not touch the next ticket or user
        IsBusy = false;
        CloseAiEditor();
        Current = null;
        VerifiedDiagnosis = null;
        History.Clear();
        WorkLogs.Clear();
        Findings = DiagnosisText = EvidenceText = ResolutionText = NewWorkLog = string.Empty;
        ErrorMessage = null;
        HasConflict = false;
        IsReadOnly = false;
        _keys.Reset();
    }

    /// <summary>Opens a ticket. A newer selection supersedes an in-flight load; the older result is discarded.</summary>
    [RelayCommand]
    public async Task LoadAsync(Guid id, CancellationToken ct)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Clear();
        IsLoading = true;
        try
        {
            var result = await _api.GetDetailAsync(id, cts.Token).ConfigureAwait(true);
            if (!cts.IsCancellationRequested)
            {
                HandleResult(result, detail => Apply(detail, keepEdits: false));
            }
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>After a stale-version conflict: refresh server state but keep everything the user typed.</summary>
    [RelayCommand]
    private async Task ReloadLatestAsync(CancellationToken ct)
    {
        if (Current is null)
        {
            return;
        }

        await RunAsync(() => _api.GetDetailAsync(Current.Id, ct), detail => Apply(detail, keepEdits: true)).ConfigureAwait(true);
    }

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
            : WriteAsync("diagnosis", DiagnosisText + "\n" + EvidenceText, (etag, key) => _api.SaveDiagnosisAsync(Current!.Id, DiagnosisText, EvidenceText, etag, key, default), () => DiagnosisText = EvidenceText = string.Empty);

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
        if (Current is not { } ticket || !IsAssignedTechnician || ticket.Status != TicketStatus.InProgress || string.IsNullOrWhiteSpace(text))
        {
            return Task.FromResult<ApiError?>(new ApiError(ApiErrorKind.Rejected, Code: "invalid_transition"));
        }

        if (IsReadOnly)
        {
            return Task.FromResult<ApiError?>(new ApiError(ApiErrorKind.Forbidden));
        }

        return WriteCoreAsync(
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
    /// </summary>
    private Task WriteAsync(string operation, string payload, Func<string, string, Task<ApiResult<Ticket>>> call, Action clearInput) =>
        WriteCoreAsync(operation, payload, call, clearInput);

    /// <summary>The guarded write. Returns null only when the write itself succeeded (a failed follow-up refresh is reported separately).</summary>
    private async Task<ApiError?> WriteCoreAsync(string operation, string payload, Func<string, string, Task<ApiResult<Ticket>>> call, Action clearInput)
    {
        var ticket = Current!;
        var key = _keys.KeyFor(operation, ticket.ETag, payload);
        var ran = false;
        var succeeded = false;
        ApiError? writeError = null;
        await RunAsync(
            async () =>
            {
                ran = true;
                var written = await call(ticket.ETag, key).ConfigureAwait(true);
                if (!written.IsSuccess)
                {
                    writeError = written.Error;
                    return ApiResult<TicketDetail>.Fail(written.Error!);
                }

                succeeded = true;
                _keys.Reset();
                clearInput();
                return await _api.GetDetailAsync(ticket.Id, default).ConfigureAwait(true);
            },
            detail =>
            {
                if (Current?.Id == detail.Ticket.Id)
                {
                    Apply(detail, keepEdits: false);
                }
            }).ConfigureAwait(true);
        if (succeeded && ErrorMessage is not null)
        {
            ErrorMessage = "Saved, but refreshing the ticket failed. Reload to see the latest state. " + ErrorMessage;
        }

        if (succeeded)
        {
            return null;
        }

        return writeError ?? new ApiError(ApiErrorKind.Rejected, Code: ran ? "not_saved" : "busy");
    }

    private async Task RunAsync(Func<Task<ApiResult<TicketDetail>>> call, Action<TicketDetail> onSuccess)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        var epoch = _epoch;
        try
        {
            var result = await call().ConfigureAwait(true);
            if (epoch == _epoch)
            {
                HandleResult(result, onSuccess);
            }
        }
        catch (OperationCanceledException)
        {
            if (epoch == _epoch)
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (epoch == _epoch)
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

    private void Apply(TicketDetail detail, bool keepEdits)
    {
        var findingsWereDirty = IsFindingsDirty;
        Current = detail.Ticket;
        AiEditor?.UpdateSourceVersion(detail.Ticket.Version);
        VerifiedDiagnosis = detail.VerifiedDiagnosis;
        if (!keepEdits || !findingsWereDirty)
        {
            Findings = detail.Ticket.Findings;
        }

        Replace(History, detail.History);
        Replace(WorkLogs, detail.History.Where(h => h.IsWorkLog).ToList());
    }

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}
