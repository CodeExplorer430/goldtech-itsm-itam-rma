using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>
/// Ticket workspace. Keeps the original report, preliminary findings, verified diagnosis/outcome, pending handover,
/// work logs and resolution as separate concepts. Availability flags only shape the UI; the API enforces role, state and
/// verification rules on every write.
/// </summary>
public sealed partial class TicketDetailViewModel : ObservableObject
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(Current), nameof(VerifiedDiagnosis), nameof(Findings), nameof(DiagnosisText), nameof(EvidenceText),
        nameof(CauseStatus), nameof(OutcomeStatus), nameof(PendingReason), nameof(PendingNote),
        nameof(ResolutionText), nameof(NewWorkLog), nameof(IsBusy), nameof(IsReadOnly), nameof(AiEditor),
    ];

    private readonly ITicketApi _api;
    private readonly SessionState _session;
    private readonly AiDraftServices _ai;
    private readonly IdempotencyKeys _keys = new();
    // Lifetime of what the workspace shows: cancelled by Clear(), so nothing started before it can reach the next ticket or user.
    private CancellationTokenSource _workspace = new();
    private CancellationTokenSource _sessionScope = new();

    /// <param name="ai">AI documentation seam. Null means AI is not configured: the editor is unavailable, never demo.</param>
    public TicketDetailViewModel(ITicketApi api, SessionState session, AiDraftServices? ai = null)
    {
        _api = api;
        _session = session;
        _ai = ai ?? AiDraftServices.None;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionState.IsSignedIn))
            {
                if (session.IsSignedIn)
                {
                    ForgetExpiredSession();
                }
                else
                {
                    _sessionScope.Cancel();
                    _sessionScope = new CancellationTokenSource();
                    IsLoading = false;
                    IsBusy = false;
                    IsWriting = false;
                    AiEditor?.CancelTransientWork();
                }

                OnPropertyChanged(nameof(IsReadOnly)); // write access follows the session: re-evaluate every command
            }
        };
    }

    public static IReadOnlyList<ChoiceOption> CauseStatusOptions { get; } =
    [
        new("Select cause...", null),
        new("Confirmed cause", TicketPresentation.ConfirmedCause),
        new("Cause not confirmed", TicketPresentation.CauseUnconfirmed),
        new("Not applicable — setup or maintenance", TicketPresentation.NotApplicable),
    ];

    public static IReadOnlyList<ChoiceOption> OutcomeStatusOptions { get; } =
    [
        new("Select outcome...", null),
        new("Problem fixed", TicketPresentation.VerifiedResolved),
        new("Temporary workaround", TicketPresentation.WorkaroundApplied),
        new("Could not reproduce", TicketPresentation.NotReproduced),
        new("Still unresolved", TicketPresentation.Unresolved),
    ];

    public static IReadOnlyList<ChoiceOption> PendingReasonOptions { get; } =
    [
        new("None (clear pending)", null),
        new("Waiting for parts", TicketPresentation.WaitingForParts),
        new("Waiting for employee", TicketPresentation.WaitingForEmployee),
        new("Waiting for external approval", TicketPresentation.WaitingForExternalApproval),
        new("Waiting for vendor / MSP", TicketPresentation.WaitingForVendor),
        new("Further checking needed", TicketPresentation.FurtherCheckingNeeded),
    ];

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
    private string? causeStatus;

    [ObservableProperty]
    private string? outcomeStatus;

    [ObservableProperty]
    private string? pendingReason;

    [ObservableProperty]
    private string pendingNote = string.Empty;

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

    /// <summary>Good news worth reading, such as an unanswered save the record turned out to hold.</summary>
    [ObservableProperty]
    private string? statusMessage;

    /// <summary>The open AI editor for the work-log note, or null. While it is open every other write on the ticket is disabled.</summary>
    [ObservableProperty]
    private AiDraftEditorViewModel? aiEditor;

    /// <summary>A write has been sent and not answered yet: leaving the ticket would hide its result.</summary>
    public bool IsWriting
    {
        get => _isWriting;
        private set => SetProperty(ref _isWriting, value);
    }

    private bool _isWriting;

    private void ForgetExpiredSession()
    {
        if (ApiError.SaysSessionExpired(ErrorMessage))
        {
            ErrorMessage = null;
        }

        AiEditor?.ForgetExpiredSession();
    }

    public bool HasTicket => Current is not null;

    public bool IsAiEditorOpen => AiEditor is not null;

    public bool IsAiUsable => _ai.Capability.IsUsable;

    /// <summary>Why AI wording help cannot be used (shown next to the entry point), or null when it can.</summary>
    public string? AiUnavailableReason => _ai.Capability.IsUsable ? null : _ai.Capability.Reason;

    public string Title => Current?.Title ?? string.Empty;

    public string ReportedProblem => Current?.Description ?? string.Empty;

    public string StatusText => Current?.StatusText ?? string.Empty;

    public bool HasTicketContext => Current?.HasContextMetadata == true;

    public string TicketContextSummary => Current?.ContextSummary ?? string.Empty;

    public bool HasPendingStatus => Current?.HasPending == true;

    public string PendingSummary => Current is { HasPending: true } t
        ? string.IsNullOrWhiteSpace(t.PendingNote) ? t.PendingReasonText : $"{t.PendingReasonText} — {t.PendingNote}"
        : "No pending next action.";

    public bool IsAssignedTechnician => _session.User is { IsTechnician: true } user && Current?.TechnicianId == user.Id;

    private bool CanWorkIgnoringEditor => _session.IsSignedIn && HasTicket && IsAssignedTechnician && !IsReadOnly && !IsBusy;

    private bool CanWork => CanWorkIgnoringEditor && !IsAiEditorOpen;

    public bool CanStart => CanWork && Current!.Status == TicketStatus.Assigned;

    public bool CanDocument => CanWork && Current!.Status == TicketStatus.InProgress;

    private string NormalizedPendingNote => PendingReason is null ? string.Empty : PendingNote.Trim();

    public bool IsPendingDirty => Current is not null
        && (PendingReason != Current.PendingReason || NormalizedPendingNote != (Current.PendingNote ?? string.Empty));

    public bool CanEditPendingNote => CanEditInput && PendingReason is not null;

    /// <summary>Anything the technician typed (or an open AI review) that is not saved yet. Opening another ticket would discard it.</summary>
    public bool HasUnsavedInput => Current is not null
        && (IsFindingsDirty || IsPendingDirty || AiEditor is not null
            || new[] { DiagnosisText, EvidenceText, ResolutionText, NewWorkLog }.Any(t => !string.IsNullOrWhiteSpace(t)));

    public bool IsFindingsDirty => Current is not null && Findings != Current.Findings;

    /// <summary>Boxes stay usable when text is left over on a ticket that can no longer take it, so it can be copied or removed.</summary>
    public bool CanEditInput => CanDocument || CanDiscardInput;

    private bool CanDiscardInput => _session.IsSignedIn && HasTicket && !IsBusy && !IsAiEditorOpen && !CanDocument && HasUnsavedInput;

    [RelayCommand(CanExecute = nameof(CanDiscardInput))]
    private void DiscardInput()
    {
        Findings = Current!.Findings;
        PendingReason = Current.PendingReason;
        PendingNote = Current.PendingNote ?? string.Empty;
        CauseStatus = null;
        OutcomeStatus = null;
        DiagnosisText = EvidenceText = ResolutionText = NewWorkLog = string.Empty;
        Detach(_ => true); // also what has no box, or whose box now shows the saved text
    }

    public bool CanOpenAiEditor => CanDocument && IsAiUsable && !string.IsNullOrWhiteSpace(NewWorkLog);

    public string DiagnosisSummary => VerifiedDiagnosis is { } d
        ? d.HasExplicitVerification
            ? $"Verified {d.At:g} (cycle {d.WorkCycle}) · {d.CauseStatusLabel} · {d.OutcomeStatusLabel}: {d.Text}"
            : $"Recorded {d.At:g} (cycle {d.WorkCycle}, legacy status unverified) · {d.CauseStatusLabel} · {d.OutcomeStatusLabel}: {d.Text}"
        : _diagnosisWithheld ? "Diagnosis details are not shown to you for this ticket." : "No verified diagnosis saved for this work cycle.";

    private bool _diagnosisWithheld;

    // A withheld ticket arrives with empty findings and no work logs: neither may read as what is on record.
    public string FindingsState => IsFindingsDirty ? "Unsaved changes" : _diagnosisWithheld ? "Findings are not shown to you for this ticket." : "Saved";

    public string WorkLogEmptyText => _diagnosisWithheld ? "Work log entries are not shown to you for this ticket." : "No work log entries yet.";

    /// <summary>Why Resolve is unavailable, or null when it can be attempted. Mirrors the server verification gate.</summary>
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

            if (!TicketPresentation.IsResolutionEligibleOutcome(VerifiedDiagnosis.OutcomeStatus))
            {
                return VerifiedDiagnosis.OutcomeStatus == TicketPresentation.Unresolved
                    ? "Current verification result is Still unresolved. Save a fixed, workaround, or could-not-reproduce verification before resolving."
                    : "Current verification status is not recorded (legacy). Save a fresh verification with a fixed, workaround, or could-not-reproduce outcome before resolving.";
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
            nameof(HasTicket), nameof(Title), nameof(ReportedProblem), nameof(StatusText), nameof(HasTicketContext), nameof(TicketContextSummary),
            nameof(HasPendingStatus), nameof(PendingSummary), nameof(IsPendingDirty), nameof(CanEditPendingNote),
            nameof(IsAssignedTechnician), nameof(CanStart), nameof(CanDocument), nameof(CanEditInput), nameof(IsFindingsDirty),
            nameof(DiagnosisSummary), nameof(ResolveBlockedReason), nameof(FindingsState), nameof(WorkLogEmptyText),
            nameof(IsAiEditorOpen), nameof(CanOpenAiEditor),
        })
        {
            OnPropertyChanged(name);
        }

        OpenAiEditorCommand.NotifyCanExecuteChanged();
        StartCommand.NotifyCanExecuteChanged();
        SaveFindingsCommand.NotifyCanExecuteChanged();
        SavePendingCommand.NotifyCanExecuteChanged();
        SaveDiagnosisCommand.NotifyCanExecuteChanged();
        AddWorkLogCommand.NotifyCanExecuteChanged();
        ResolveCommand.NotifyCanExecuteChanged();
        DiscardInputCommand.NotifyCanExecuteChanged();
    }

    public void Clear()
    {
        _workspace.Cancel();
        _workspace = new CancellationTokenSource();
        IsBusy = false;
        IsWriting = false;
        IsLoading = false;
        CloseAiEditor();
        _diagnosisWithheld = false;
        Current = null;
        VerifiedDiagnosis = null;
        History.Clear();
        WorkLogs.Clear();
        Findings = DiagnosisText = EvidenceText = ResolutionText = NewWorkLog = PendingNote = string.Empty;
        PendingReason = null;
        CauseStatus = null;
        OutcomeStatus = null;
        ErrorMessage = null;
        StatusMessage = null;
        HasConflict = false;
        IsReadOnly = false;
        _keys.Reset();
        _unanswered.Clear();
        _detached.Clear();
        _stale = false;
    }

    /// <summary>Opens a ticket. A newer selection supersedes an in-flight load; the older result is discarded.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    public async Task LoadAsync(Guid id, CancellationToken ct)
    {
        var sessionGen = _session.Generation;
        if (!_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        Clear();
        var workspace = _workspace.Token;
        var sessionScope = _sessionScope.Token;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, workspace, sessionScope);
        IsLoading = true;
        try
        {
            var result = await _api.GetDetailAsync(id, cts.Token).ConfigureAwait(true);
            if (!cts.IsCancellationRequested && _session.IsCurrentSession(sessionGen))
            {
                HandleResult(result, sessionGen, detail => Apply(detail, keepFindings: false, keepPending: false));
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
                IsLoading = false;
            }
        }
    }

    /// <summary>After a stale-version conflict: refresh server state but keep everything the user typed.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ReloadLatestAsync(CancellationToken ct)
    {
        var sessionGen = _session.Generation;
        if (Current is null || !_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, _workspace.Token, _sessionScope.Token);
        await RunAsync(sessionGen, () => _api.GetDetailAsync(Current.Id, cts.Token), ApplyReload).ConfigureAwait(true);
    }

    /// <summary>Applies a reload and, when the ticket moved on under unsaved input, says what saving that input would now do.</summary>
    private void ApplyReload(TicketDetail detail)
    {
        var before = Current!;
        var findingsWereDirty = IsFindingsDirty;
        Apply(detail, keepFindings: true, keepPending: true);
        if (detail.Ticket.Version == before.Version || !HasUnsavedInput)
        {
            return;
        }

        ErrorMessage = findingsWereDirty && IsFindingsDirty && detail.Ticket.Findings != before.Findings
            ? "The saved findings were changed since you started editing. Your text is kept, and saving it will replace the newer findings: check the history first."
            : "The ticket changed since you last read it. Your input is kept: check the history before saving, because it may already be there.";
    }

    private void Apply(TicketDetail detail, bool keepFindings, bool keepPending)
    {
        _stale = false;
        var findingsWereDirty = IsFindingsDirty;
        var pendingWasDirty = IsPendingDirty;
        _diagnosisWithheld = detail.DiagnosisWithheld; // before Current, whose change refreshes the summary
        Current = detail.Ticket;
        AiEditor?.UpdateSourceVersion(detail.Ticket.Version);
        VerifiedDiagnosis = detail.VerifiedDiagnosis;
        if (!keepFindings || !findingsWereDirty)
        {
            Findings = detail.Ticket.Findings;
        }

        if (!keepPending || !pendingWasDirty)
        {
            PendingReason = detail.Ticket.PendingReason;
            PendingNote = detail.Ticket.PendingNote ?? string.Empty;
        }

        Replace(History, detail.History);
        Replace(WorkLogs, detail.History.Where(h => h.IsWorkLog).ToList());
        Reconcile();
    }

    private void HandleResult(ApiResult<TicketDetail> result, long sessionGen, Action<TicketDetail> onSuccess)
    {
        if (!_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        StatusMessage = null;
        if (result.IsSuccess)
        {
            ErrorMessage = null;
            HasConflict = false;
            onSuccess(result.Value!);
            return;
        }

        if (result.Error!.Kind == ApiErrorKind.Unauthorized && !_session.ReportExpiredIfCurrent(sessionGen))
        {
            return;
        }

        ErrorMessage = result.Error.UserMessage;
        if (result.Error.Code == ApiError.OutcomeUnknownCode || result.Error.IsMissingPrecondition)
        {
            HasConflict = true; // offers "Reload latest"
        }

        if (result.Error.Kind == ApiErrorKind.Forbidden)
        {
            IsReadOnly = true;
        }
        else if (result.Error.Kind == ApiErrorKind.StaleVersion)
        {
            HasConflict = true;
        }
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
