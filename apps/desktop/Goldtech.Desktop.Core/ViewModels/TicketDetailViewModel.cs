using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>
/// Diagnosis and resolution for one ticket. Keeps reported symptom, findings, verified diagnosis and resolution as
/// separate fields; a work log never enables Resolve. The server stays authoritative for every rule.
/// </summary>
public sealed partial class TicketDetailViewModel : ObservableObject
{
    private readonly ITicketApi _api;
    private readonly SessionState _session;
    private string _savedFindings = string.Empty;
    private string _savedDiagnosis = string.Empty;
    private string? _workLogKey;

    public TicketDetailViewModel(ITicketApi api, SessionState session)
    {
        _api = api;
        _session = session;
    }

    public ObservableCollection<WorkLogEntry> WorkLogs { get; } = [];

    public ObservableCollection<HistoryEntry> History { get; } = [];

    public IReadOnlyList<TicketStatus> AllowedTransitions { get; private set; } = [];

    /// <summary>Server-allowed transitions other than Resolve, which has its own guarded command.</summary>
    public IEnumerable<TicketStatus> AdvanceTargets => AllowedTransitions.Where(t => t != TicketStatus.Resolved);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(ResolveBlockedReason))]
    [NotifyCanExecuteChangedFor(nameof(AddWorkLogCommand), nameof(SaveDiagnosisCommand), nameof(ResolveCommand), nameof(AdvanceCommand))]
    private string? ticketId;

    [ObservableProperty]
    private string title = string.Empty;

    [ObservableProperty]
    private TicketStatus status;

    [ObservableProperty]
    private TicketPriority priority;

    [ObservableProperty]
    private string reportedProblem = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDiagnosisDirty))]
    [NotifyCanExecuteChangedFor(nameof(SaveDiagnosisCommand))]
    private string findings = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDiagnosisDirty), nameof(ResolveBlockedReason))]
    [NotifyCanExecuteChangedFor(nameof(SaveDiagnosisCommand), nameof(ResolveCommand))]
    private string verifiedDiagnosis = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResolveBlockedReason))]
    [NotifyCanExecuteChangedFor(nameof(ResolveCommand))]
    private string resolutionSummary = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddWorkLogCommand))]
    private string newWorkLog = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(AddWorkLogCommand), nameof(SaveDiagnosisCommand), nameof(ResolveCommand), nameof(AdvanceCommand))]
    private bool isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    [NotifyCanExecuteChangedFor(nameof(AddWorkLogCommand), nameof(SaveDiagnosisCommand), nameof(ResolveCommand), nameof(AdvanceCommand))]
    private bool isReadOnly;

    [ObservableProperty]
    private bool hasConflict;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string version = string.Empty;

    public bool CanEdit => TicketId is not null && !IsReadOnly && !IsBusy;

    public bool IsDiagnosisDirty => Findings != _savedFindings || VerifiedDiagnosis != _savedDiagnosis;

    /// <summary>Why Resolve is unavailable, or null when it is permitted. Requires a SAVED verified diagnosis.</summary>
    public string? ResolveBlockedReason
    {
        get
        {
            if (!AllowedTransitions.Contains(TicketStatus.Resolved))
            {
                return "The server does not currently allow resolving this ticket.";
            }

            if (string.IsNullOrWhiteSpace(_savedDiagnosis) || IsDiagnosisDirty)
            {
                return "Save a verified diagnosis before resolving. A work log or findings note alone does not resolve a ticket.";
            }

            return string.IsNullOrWhiteSpace(ResolutionSummary) ? "Enter the completed repair/resolution summary." : null;
        }
    }

    [RelayCommand]
    public async Task LoadAsync(string id, CancellationToken ct)
    {
        await RunAsync(() => _api.GetAsync(id, ct), detail => Apply(detail, keepEdits: false)).ConfigureAwait(true);
    }

    /// <summary>After a conflict: refresh server state (version, logs, history) but keep what the user typed.</summary>
    [RelayCommand]
    public async Task ReloadLatestAsync(CancellationToken ct)
    {
        if (TicketId is null)
        {
            return;
        }

        await RunAsync(() => _api.GetAsync(TicketId, ct), detail => Apply(detail, keepEdits: true)).ConfigureAwait(true);
    }

    private bool CanAddWorkLog() => CanEdit && !string.IsNullOrWhiteSpace(NewWorkLog);

    [RelayCommand(CanExecute = nameof(CanAddWorkLog))]
    private async Task AddWorkLogAsync(CancellationToken ct)
    {
        if (!CanAddWorkLog())
        {
            return;
        }

        var key = _workLogKey ??= Guid.NewGuid().ToString("N");
        await RunAsync(
            () => _api.AddWorkLogAsync(TicketId!, NewWorkLog.Trim(), Version, key, ct),
            detail =>
            {
                _workLogKey = null;
                NewWorkLog = string.Empty;
                Apply(detail, keepEdits: true);
            }).ConfigureAwait(true);
    }

    partial void OnNewWorkLogChanged(string value) => _workLogKey = null;

    private bool CanSaveDiagnosis() => CanEdit && IsDiagnosisDirty;

    [RelayCommand(CanExecute = nameof(CanSaveDiagnosis))]
    private async Task SaveDiagnosisAsync(CancellationToken ct)
    {
        if (!CanSaveDiagnosis())
        {
            return;
        }

        await RunAsync(
            () => _api.SaveDiagnosisAsync(TicketId!, Findings, VerifiedDiagnosis, Version, ct),
            detail => Apply(detail, keepEdits: false)).ConfigureAwait(true);
    }

    private bool CanResolve() => CanEdit && ResolveBlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanResolve))]
    private Task ResolveAsync(CancellationToken ct) => CanResolve() ? TransitionAsync(TicketStatus.Resolved, ResolutionSummary, ct) : Task.CompletedTask;

    private bool CanAdvance(TicketStatus target) => CanEdit && target != TicketStatus.Resolved && AllowedTransitions.Contains(target);

    [RelayCommand(CanExecute = nameof(CanAdvance))]
    private Task AdvanceAsync(TicketStatus target, CancellationToken ct) => CanAdvance(target) ? TransitionAsync(target, null, ct) : Task.CompletedTask;

    private async Task TransitionAsync(TicketStatus target, string? summary, CancellationToken ct)
    {
        var key = Guid.NewGuid().ToString("N");
        await RunAsync(
            () => _api.TransitionAsync(TicketId!, target, summary, Version, key, ct),
            detail => Apply(detail, keepEdits: false)).ConfigureAwait(true);
    }

    /// <summary>Runs one API call with a busy guard and maps failures to state; unsaved input is never cleared on failure.</summary>
    private async Task RunAsync(Func<Task<ApiResult<TicketDetail>>> call, Action<TicketDetail> onSuccess)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await call().ConfigureAwait(true);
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
                case ApiErrorKind.Conflict:
                    HasConflict = true;
                    break;
            }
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

    private void Apply(TicketDetail detail, bool keepEdits)
    {
        var wasFindingsDirty = Findings != _savedFindings;
        var wasDiagnosisDirty = VerifiedDiagnosis != _savedDiagnosis;
        TicketId = detail.Id;
        Title = detail.Title;
        Status = detail.Status;
        Priority = detail.Priority;
        ReportedProblem = detail.ReportedProblem;
        Version = detail.Version;
        AllowedTransitions = detail.AllowedTransitions;
        _savedFindings = detail.Findings;
        _savedDiagnosis = detail.VerifiedDiagnosis;
        if (!keepEdits || !wasFindingsDirty)
        {
            Findings = detail.Findings;
        }

        if (!keepEdits || !wasDiagnosisDirty)
        {
            VerifiedDiagnosis = detail.VerifiedDiagnosis;
        }

        if (!keepEdits)
        {
            ResolutionSummary = detail.ResolutionSummary;
        }

        Replace(WorkLogs, detail.WorkLogs);
        Replace(History, detail.History);
        OnPropertyChanged(nameof(AllowedTransitions));
        OnPropertyChanged(nameof(AdvanceTargets));
        OnPropertyChanged(nameof(IsDiagnosisDirty));
        OnPropertyChanged(nameof(ResolveBlockedReason));
        SaveDiagnosisCommand.NotifyCanExecuteChanged();
        ResolveCommand.NotifyCanExecuteChanged();
        AdvanceCommand.NotifyCanExecuteChanged();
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
