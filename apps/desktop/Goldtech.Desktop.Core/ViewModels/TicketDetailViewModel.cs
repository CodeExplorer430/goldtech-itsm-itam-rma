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
/// </summary>
public sealed partial class TicketDetailViewModel : ObservableObject
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(Current), nameof(VerifiedDiagnosis), nameof(Findings), nameof(DiagnosisText), nameof(EvidenceText),
        nameof(ResolutionText), nameof(NewWorkLog), nameof(IsBusy), nameof(IsReadOnly),
    ];

    private readonly ITicketApi _api;
    private readonly SessionState _session;
    private readonly IdempotencyKeys _keys = new();
    private CancellationTokenSource? _loadCts;

    private readonly AiDraftServices? _ai;

    /// <param name="ai">AI editor port and capability. Null hides the entry point (tests, or hosts that do not offer it).</param>
    public TicketDetailViewModel(ITicketApi api, SessionState session, AiDraftServices? ai = null)
    {
        _api = api;
        _session = session;
        _ai = ai;
    }

    /// <summary>The open AI editor for the work-log note, or null. Always closed when another ticket is opened.</summary>
    [ObservableProperty]
    private AiDraftEditorViewModel? aiEditor;

    public bool OffersAiEditor => _ai is not null;

    /// <summary>Why AI help is unavailable, shown next to the entry point. Empty when it is usable.</summary>
    public string AiNotice => _ai is { Capability.IsUsable: false } ai ? ai.Capability.Reason : string.Empty;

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

    public bool HasTicket => Current is not null;

    public string Title => Current?.Title ?? string.Empty;

    public string ReportedProblem => Current?.Description ?? string.Empty;

    public string StatusText => Current?.StatusText ?? string.Empty;

    public bool IsAssignedTechnician => _session.User is { IsTechnician: true } user && Current?.TechnicianId == user.Id;

    private bool CanWork => HasTicket && IsAssignedTechnician && !IsReadOnly && !IsBusy;

    public bool CanStart => CanWork && Current!.Status == TicketStatus.Assigned;

    public bool CanDocument => CanWork && Current!.Status == TicketStatus.InProgress;

    public bool IsFindingsDirty => Current is not null && Findings != Current.Findings;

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
            nameof(CanDocument), nameof(IsWorkLogEditable), nameof(IsFindingsDirty), nameof(DiagnosisSummary), nameof(ResolveBlockedReason),
        })
        {
            OnPropertyChanged(name);
        }

        StartCommand.NotifyCanExecuteChanged();
        SaveFindingsCommand.NotifyCanExecuteChanged();
        SaveDiagnosisCommand.NotifyCanExecuteChanged();
        AddWorkLogCommand.NotifyCanExecuteChanged();
        OpenAiEditorCommand.NotifyCanExecuteChanged();
        ResolveCommand.NotifyCanExecuteChanged();
    }

    public void Clear()
    {
        Current = null;
        VerifiedDiagnosis = null;
        History.Clear();
        WorkLogs.Clear();
        Findings = DiagnosisText = EvidenceText = ResolutionText = NewWorkLog = string.Empty;
        CloseAiEditor();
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

    private bool CanAddWorkLog() => CanDocument && AiEditor is null && !string.IsNullOrWhiteSpace(NewWorkLog);

    /// <summary>The note box is locked while the AI editor holds a snapshot of it, so the note cannot be saved twice.</summary>
    public bool IsWorkLogEditable => CanDocument && AiEditor is null;

    [RelayCommand(CanExecute = nameof(CanAddWorkLog), AllowConcurrentExecutions = true)]
    private Task AddWorkLogAsync() =>
        !CanAddWorkLog() ? Task.CompletedTask : WriteAsync("worklogs", NewWorkLog, (etag, key) => _api.AddWorkLogAsync(Current!.Id, NewWorkLog, etag, key, default), () => NewWorkLog = string.Empty);

    private bool CanOpenAiEditor() => _ai is not null && CanDocument && AiEditor is null && !string.IsNullOrWhiteSpace(NewWorkLog);

    /// <summary>Opens the review editor for the current work-log note. Nothing is generated until the user asks.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenAiEditor))]
    private void OpenAiEditor()
    {
        if (!CanOpenAiEditor() || Current is not { } ticket)
        {
            return;
        }

        var editor = new AiDraftEditorViewModel(_ai!.Api, _ai.Capability, AiDraftContext.Worklog(ticket.Id, NewWorkLog), SaveAcceptedWorkLogAsync);
        editor.Finished += OnAiEditorFinished;
        AiEditor = editor;
    }

    private void OnAiEditorFinished(object? sender, AiDraftOutcome outcome)
    {
        if (ReferenceEquals(sender, AiEditor))
        {
            CloseAiEditor();
        }
    }

    private void CloseAiEditor()
    {
        if (AiEditor is { } editor)
        {
            editor.Finished -= OnAiEditorFinished;
            editor.CancelRequestCommand.Execute(null);
            AiEditor = null;
        }
    }

    partial void OnAiEditorChanged(AiDraftEditorViewModel? value)
    {
        OpenAiEditorCommand.NotifyCanExecuteChanged();
        AddWorkLogCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsWorkLogEditable));
    }

    /// <summary>
    /// The accepted text is saved through the same authorized work-log command as a typed note: current ETag, idempotency key
    /// reused only for an identical retry, busy guard against a concurrent write. Returns null when saved.
    /// </summary>
    private async Task<ApiError?> SaveAcceptedWorkLogAsync(string text, CancellationToken ct)
    {
        if (Current is not { } ticket || !CanDocument || IsBusy)
        {
            return new ApiError(ApiErrorKind.Rejected, Code: "not_documentable");
        }

        ApiError? error = null;
        var key = _keys.KeyFor("worklogs", ticket.ETag, text);
        await RunAsync(
            async () =>
            {
                var written = await _api.AddWorkLogAsync(ticket.Id, text, ticket.ETag, key, ct).ConfigureAwait(true);
                if (!written.IsSuccess)
                {
                    error = written.Error;
                    return ApiResult<TicketDetail>.Fail(written.Error!);
                }

                _keys.Reset();
                NewWorkLog = string.Empty;
                return await _api.GetDetailAsync(ticket.Id, default).ConfigureAwait(true);
            },
            detail =>
            {
                if (Current?.Id == detail.Ticket.Id)
                {
                    Apply(detail, keepEdits: false);
                }
            }).ConfigureAwait(true);
        return error;
    }

    private bool CanResolve() => CanDocument && ResolveBlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanResolve), AllowConcurrentExecutions = true)]
    private Task ResolveAsync() =>
        !CanResolve() ? Task.CompletedTask : WriteAsync("resolve", ResolutionText, (etag, key) => _api.ResolveAsync(Current!.Id, ResolutionText, etag, key, default), () => ResolutionText = string.Empty);

    /// <summary>
    /// One guarded write: busy flag blocks duplicate submits; the idempotency key is reused only for an identical retry;
    /// on success the ticket is re-read (history, diagnosis, new ETag); on any failure the user's input is kept.
    /// </summary>
    private async Task WriteAsync(string operation, string payload, Func<string, string, Task<ApiResult<Ticket>>> call, Action clearInput)
    {
        var ticket = Current!;
        var key = _keys.KeyFor(operation, ticket.ETag, payload);
        var succeeded = false;
        await RunAsync(
            async () =>
            {
                var written = await call(ticket.ETag, key).ConfigureAwait(true);
                if (!written.IsSuccess)
                {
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
    }

    private async Task RunAsync(Func<Task<ApiResult<TicketDetail>>> call, Action<TicketDetail> onSuccess)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            HandleResult(await call().ConfigureAwait(true), onSuccess);
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Cancelled.";
        }
        finally
        {
            IsBusy = false;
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
