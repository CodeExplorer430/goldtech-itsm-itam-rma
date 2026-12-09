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
    // Lifetime of what the workspace shows: cancelled by Clear(), so nothing started before it can reach the next ticket or user.
    private CancellationTokenSource _workspace = new();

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

                OnPropertyChanged(nameof(IsReadOnly)); // write access follows the session: re-evaluate every command
            }
        };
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

    public bool IsAssignedTechnician => _session.User is { IsTechnician: true } user && Current?.TechnicianId == user.Id;

    private bool CanWorkIgnoringEditor => _session.IsSignedIn && HasTicket && IsAssignedTechnician && !IsReadOnly && !IsBusy;

    private bool CanWork => CanWorkIgnoringEditor && !IsAiEditorOpen;

    public bool CanStart => CanWork && Current!.Status == TicketStatus.Assigned;

    public bool CanDocument => CanWork && Current!.Status == TicketStatus.InProgress;

    /// <summary>Anything the technician typed (or an open AI review) that is not saved yet. Opening another ticket would discard it.</summary>
    public bool HasUnsavedInput => Current is not null
        && (IsFindingsDirty || AiEditor is not null || new[] { DiagnosisText, EvidenceText, ResolutionText, NewWorkLog }.Any(t => !string.IsNullOrWhiteSpace(t)));

    public bool IsFindingsDirty => Current is not null && Findings != Current.Findings;

    /// <summary>Boxes stay usable when text is left over on a ticket that can no longer take it, so it can be copied or removed.</summary>
    public bool CanEditInput => CanDocument || CanDiscardInput;

    private bool CanDiscardInput => _session.IsSignedIn && HasTicket && !IsBusy && !IsAiEditorOpen && !CanDocument && HasUnsavedInput;

    [RelayCommand(CanExecute = nameof(CanDiscardInput))]
    private void DiscardInput()
    {
        Findings = Current!.Findings;
        DiagnosisText = EvidenceText = ResolutionText = NewWorkLog = string.Empty;
        Detach(_ => true); // also what has no box, or whose box now shows the saved text
    }

    public bool CanOpenAiEditor => CanDocument && IsAiUsable && !string.IsNullOrWhiteSpace(NewWorkLog);

    public string DiagnosisSummary => VerifiedDiagnosis is { } d
        ? $"Verified {d.At:g} (cycle {d.WorkCycle}): {d.Text}"
        : _diagnosisWithheld ? "Diagnosis details are not shown to you for this ticket." : "No verified diagnosis saved for this work cycle.";

    private bool _diagnosisWithheld;

    // A withheld ticket arrives with empty findings and no work logs: neither may read as what is on record.
    public string FindingsState => IsFindingsDirty ? "Unsaved changes" : _diagnosisWithheld ? "Findings are not shown to you for this ticket." : "Saved";

    public string WorkLogEmptyText => _diagnosisWithheld ? "Work log entries are not shown to you for this ticket." : "No work log entries yet.";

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
            nameof(CanDocument), nameof(CanEditInput), nameof(IsFindingsDirty), nameof(DiagnosisSummary), nameof(ResolveBlockedReason),
            nameof(FindingsState), nameof(WorkLogEmptyText),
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
        Findings = DiagnosisText = EvidenceText = ResolutionText = NewWorkLog = string.Empty;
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
    [RelayCommand]
    public async Task LoadAsync(Guid id, CancellationToken ct)
    {
        Clear();
        var workspace = _workspace.Token;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, workspace);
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
            if (!workspace.IsCancellationRequested)
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (!workspace.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>After a stale-version conflict: refresh server state but keep everything the user typed.</summary>
    [RelayCommand]
    private async Task ReloadLatestAsync(CancellationToken ct)
    {
        if (Current is null || !_session.IsSignedIn)
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct, _workspace.Token);
        await RunAsync(() => _api.GetDetailAsync(Current.Id, cts.Token), ApplyReload).ConfigureAwait(true);
    }

    /// <summary>Applies a reload and, when the ticket moved on under unsaved input, says what saving that input would now do.</summary>
    private void ApplyReload(TicketDetail detail)
    {
        var before = Current!;
        var findingsWereDirty = IsFindingsDirty;
        Apply(detail, keepEdits: true);
        if (detail.Ticket.Version == before.Version || !HasUnsavedInput)
        {
            return;
        }

        ErrorMessage = findingsWereDirty && IsFindingsDirty && detail.Ticket.Findings != before.Findings
            ? "The saved findings were changed since you started editing. Your text is kept, and saving it will replace the newer findings: check the history first."
            : "The ticket changed since you last read it. Your input is kept: check the history before saving, because it may already be there.";
    }

    private void Apply(TicketDetail detail, bool keepEdits)
    {
        _stale = false;
        var findingsWereDirty = IsFindingsDirty;
        _diagnosisWithheld = detail.DiagnosisWithheld; // before Current, whose change refreshes the summary
        Current = detail.Ticket;
        AiEditor?.UpdateSourceVersion(detail.Ticket.Version);
        VerifiedDiagnosis = detail.VerifiedDiagnosis;
        if (!keepEdits || !findingsWereDirty)
        {
            Findings = detail.Ticket.Findings;
        }

        Replace(History, detail.History);
        Replace(WorkLogs, detail.History.Where(h => h.IsWorkLog).ToList());
        Reconcile();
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
