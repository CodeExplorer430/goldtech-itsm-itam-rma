using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Technical assessment of one customer product service case (SPEC-004). Intake data is read-only. Only the assigned
/// technician can start the assessment, and only while it is in progress can the technician edit findings, the disposition
/// RECOMMENDATION and repair/diagnostic actions; one save writes all three server fields. Availability flags only shape the UI:
/// the server decides every rule. There is no assign, release, return or approval command.
/// </summary>
public sealed partial class RmaAssessmentViewModel : ObservableObject
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(Current), nameof(DiagnosisText), nameof(SelectedDisposition), nameof(RecommendationNotes), nameof(RawFindings),
        nameof(RawDisposition), nameof(FindingsIsRaw), nameof(DispositionIsRaw), nameof(EvidenceIsRaw), nameof(SavedActions),
        nameof(RepairDescription), nameof(RepairParts), nameof(RepairMinutesText), nameof(IsBusy), nameof(IsReadOnly),
    ];

    private static readonly string[] Derived =
    [
        nameof(HasCase), nameof(Stage), nameof(StageText), nameof(IsAssessing), nameof(IsAssignedTechnician), nameof(ShowStart), nameof(CanStart), nameof(CanEdit),
        nameof(IsDraftDirty), nameof(ServerChangeNotice),
        nameof(DraftProblem), nameof(CompleteBlockedReason), nameof(ReadOnlyReason), nameof(RepairProblem), nameof(NotesCounter),
        nameof(FindingsCounter), nameof(EvidenceCounter), nameof(Product), nameof(SelectedDispositionOption), nameof(ReleasedText),
        nameof(ShowStructuredFindings), nameof(ShowStructuredDisposition), nameof(HasPendingActions), nameof(RawNotice),
    ];

    private readonly IRmaAssessmentApi _api;
    private readonly SessionState? _session;
    private readonly IdempotencyKeys _keys = new();
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _auxCts;
    private int _epoch; // bumped by Reset: a write or reload that started before it must not touch the next case or user

    public RmaAssessmentViewModel(IRmaAssessmentApi api, SessionState? session = null)
    {
        _api = api;
        _session = session;
        FindingRows.CollectionChanged += OnRowsChanged;
        PendingActions.CollectionChanged += (_, _) => Refresh();
        if (session is not null)
        {
            session.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(SessionState.User) or nameof(SessionState.IsSignedIn))
                {
                    Refresh();
                }
            };
        }
    }

    public static IReadOnlyList<ChoiceOption<RecommendedDisposition>> DispositionOptions { get; } =
        [.. Enum.GetValues<RecommendedDisposition>().Select(d => new ChoiceOption<RecommendedDisposition>(d, d.Label()))];

    public ObservableCollection<FindingRowViewModel> FindingRows { get; } = [];

    /// <summary>New repair/diagnostic action lines not saved yet. Saved lines are read-only and never edited by the client.</summary>
    public ObservableCollection<string> PendingActions { get; } = [];

    [ObservableProperty]
    private RmaCase? current;

    [ObservableProperty]
    private IReadOnlyList<ServiceHistoryEntry> history = [];

    [ObservableProperty]
    private string? historyMessage;

    /// <summary>True once the server's history for the open case was read, so an empty list can say so instead of looking unloaded.</summary>
    [ObservableProperty]
    private bool historyLoaded;

    [ObservableProperty]
    private ServiceReport? report;

    [ObservableProperty]
    private string? reportMessage;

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

    public bool HasCase => Current is not null;

    public CaseStage Stage => Current?.Stage ?? CaseStage.Unknown;

    public CustomerProduct? Product => Current?.Product;

    public string StageText => Current is null ? string.Empty : Stage.Label();

    public bool IsAssessing => Stage == CaseStage.Assessing;

    public string? ReleasedText => Current?.ReleasedAt is { } at ? "Released in Web on " + at.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) + "." : null;

    /// <summary>
    /// UI hint from the server's own assignment field: only the signed-in technician the case is assigned to can change it.
    /// A Supervisor or other role can read the case (the server lists it) but is shown no write command. The server still
    /// authorizes every write and its refusal (403) wins.
    /// </summary>
    public bool IsAssignedTechnician => _session?.User is { IsTechnician: true } user && Current?.TechnicianId == user.Id;

    /// <summary>The "Start assessment" command is offered to the assigned technician for an assigned case; the server still checks assignment and role.</summary>
    public bool ShowStart => Stage == CaseStage.Assigned && IsAssignedTechnician && !IsReadOnly;

    public bool CanStart => ShowStart && !IsBusy && IsSignedIn;

    /// <summary>Editing is offered only to the assigned technician while the assessment is in progress and the server has not refused the account.</summary>
    public bool CanEdit => Stage == CaseStage.Assessing && IsAssignedTechnician && !IsReadOnly && !IsBusy && IsSignedIn;

    private bool IsSignedIn => _session?.IsSignedIn ?? true;

    /// <summary>Why nothing can be edited right now, or null while the assigned technician has the assessment in progress.</summary>
    public string? ReadOnlyReason => Current is null
        ? null
        : Stage switch
        {
            CaseStage.Received => "Not assigned to a technician yet. A Supervisor assigns cases in Web; nothing can be edited here.",
            CaseStage.Assessed => "The technical assessment is completed. The record is read-only; release is handled by Web staff.",
            CaseStage.Released => "Released by Web staff. The record is read-only.",
            CaseStage.Assigned or CaseStage.Assessing when !IsAssignedTechnician => NotAssignedToYouReason,
            CaseStage.Assigned => "Assigned. Start the assessment to begin editing findings, disposition and actions.",
            CaseStage.Assessing => null,
            _ => "The server reported a stage this app does not know. The record is read-only.",
        };

    public const string NotAssignedToYouReason = "Only the technician assigned to this case can change it. You can read it here.";

    /// <summary>Opens a case. A newer request supersedes an in-flight load; the older result is discarded (latest wins).</summary>
    [RelayCommand]
    public async Task LoadAsync(Guid caseId, CancellationToken ct)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Clear();
        IsLoading = true;
        var loaded = false;
        try
        {
            var result = await _api.GetCaseAsync(caseId, cts.Token).ConfigureAwait(true);
            if (!cts.IsCancellationRequested)
            {
                loaded = Handle(result, c => Apply(c, keepEdits: false));
            }
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                ErrorMessage = "Loading was cancelled.";
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                IsLoading = false;
            }
        }

        if (loaded && !cts.IsCancellationRequested)
        {
            await RefreshAuxiliaryAsync(caseId).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private void CancelLoad() => _loadCts?.Cancel();

    /// <summary>After a stale-version conflict: refresh the server record but keep everything the technician typed.</summary>
    [RelayCommand]
    private async Task ReloadLatestAsync()
    {
        if (Current is not { } c || IsBusy || !IsSignedIn)
        {
            return;
        }

        if (await RunAsync(() => _api.GetCaseAsync(c.CaseId, default), latest => Apply(latest, keepEdits: true)).ConfigureAwait(true))
        {
            await RefreshAuxiliaryAsync(c.CaseId).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanStart), AllowConcurrentExecutions = true)]
    private Task StartAssessmentAsync() =>
        !CanStart
            ? Task.CompletedTask
            : WriteAsync("start", string.Empty, (etag, key) => _api.StartAssessmentAsync(Current!.CaseId, etag, key, default));

    private bool CanSaveDraft() => CanEdit && IsDraftDirty && DraftProblem is null;

    [RelayCommand(CanExecute = nameof(CanSaveDraft), AllowConcurrentExecutions = true)]
    private Task SaveDraftAsync()
    {
        if (!CanSaveDraft())
        {
            return Task.CompletedTask;
        }

        var draft = BuildDraft();
        return WriteAsync("save", draft.Signature(), (etag, key) => _api.SaveAssessmentAsync(Current!.CaseId, draft, etag, key, default));
    }

    private bool CanComplete() => CanEdit && CompleteBlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanComplete), AllowConcurrentExecutions = true)]
    private Task CompleteEvaluationAsync() =>
        !CanComplete()
            ? Task.CompletedTask
            : WriteAsync("complete", string.Empty, (etag, key) => _api.CompleteAssessmentAsync(Current!.CaseId, etag, key, default));

    /// <summary>A start, save or complete has been sent and not answered yet: leaving the case would hide its result.</summary>
    public bool IsWriting
    {
        get => _isWriting;
        private set => SetProperty(ref _isWriting, value);
    }

    private bool _isWriting;

    /// <summary>Cancels work in flight, then clears like <see cref="Clear"/>, so a late result cannot reappear.</summary>
    public void Reset()
    {
        _loadCts?.Cancel();
        _loadCts = null; // the cancelled load must not report a message or touch state after the reset
        Clear();
    }

    public void Clear()
    {
        _epoch++; // results of a write or reload that started before this point are ignored when they arrive
        IsBusy = false; // the abandoned call must not block writes on the next case or for the next user
        IsWriting = false;
        _auxCts?.Cancel();
        IsLoading = false;
        Current = null;
        ClearEditor();
        History = [];
        HistoryLoaded = false;
        HistoryMessage = ReportMessage = ErrorMessage = null;
        Report = null;
        HasConflict = false;
        IsReadOnly = false;
        _keys.Reset();
    }

    /// <summary>
    /// One guarded write: the busy flag blocks duplicate submits; the idempotency key is reused only for an identical retry
    /// on the same version; on any failure the technician's input is kept.
    /// </summary>
    private async Task WriteAsync(string operation, string payload, Func<string, string, Task<ApiResult<RmaCase>>> call)
    {
        if (IsBusy)
        {
            return;
        }

        IsWriting = true;
        var target = Current!;
        var epoch = _epoch;
        var key = _keys.KeyFor(operation, target.ETag, payload);
        bool ok;
        try
        {
            ok = await RunAsync(
                async () =>
                {
                    var result = await call(target.ETag, key).ConfigureAwait(true);
                    if (!result.IsSuccess)
                    {
                        return ApiResult<RmaCase>.Fail(result.Error!.ForWrite());
                    }

                    if (epoch == _epoch)
                    {
                        _keys.Reset();
                    }

                    return result;
                },
                updated =>
                {
                    if (Current?.CaseId == updated.CaseId)
                    {
                        Apply(updated, keepEdits: false);
                    }
                }).ConfigureAwait(true);
        }
        finally
        {
            if (epoch == _epoch)
            {
                IsWriting = false;
            }
        }

        if (ok)
        {
            await RefreshAuxiliaryAsync(target.CaseId).ConfigureAwait(true);
        }
    }

    private async Task<bool> RunAsync(Func<Task<ApiResult<RmaCase>>> call, Action<RmaCase> onSuccess)
    {
        if (IsBusy)
        {
            return false;
        }

        var epoch = _epoch;
        IsBusy = true;
        try
        {
            var result = await call().ConfigureAwait(true);
            return epoch == _epoch && Handle(result, onSuccess); // a result from before a Reset is dropped, success or failure
        }
        catch (OperationCanceledException)
        {
            if (epoch == _epoch)
            {
                ErrorMessage = "Cancelled.";
            }

            return false;
        }
        finally
        {
            if (epoch == _epoch)
            {
                IsBusy = false; // after a Reset the flag already belongs to the next call
            }
        }
    }

    private bool Handle(ApiResult<RmaCase> result, Action<RmaCase> onSuccess)
    {
        if (result.IsSuccess)
        {
            ErrorMessage = null;
            HasConflict = false;
            onSuccess(result.Value!);
            return true;
        }

        ReportFailure(result.Error!);
        return false;
    }

    private void ReportFailure(ApiError error)
    {
        ErrorMessage = RmaErrorText.For(error);
        if (error.Code == ApiError.OutcomeUnknownCode)
        {
            HasConflict = true; // offers "Reload latest"
        }

        switch (error.Kind)
        {
            case ApiErrorKind.Unauthorized:
                _session?.ReportExpired();
                break;
            case ApiErrorKind.Forbidden:
                IsReadOnly = true;
                break;
            case ApiErrorKind.StaleVersion:
                HasConflict = true;
                break;
        }
    }

    /// <summary>History and report come from the server after every load or write; a failure here never blocks the assessment.</summary>
    private async Task RefreshAuxiliaryAsync(Guid caseId)
    {
        _auxCts?.Cancel();
        var cts = _auxCts = new CancellationTokenSource();
        try
        {
            var historyResult = await _api.GetHistoryAsync(caseId, cts.Token).ConfigureAwait(true);
            if (Superseded(cts, caseId))
            {
                return;
            }

            if (historyResult.IsSuccess)
            {
                History = historyResult.Value!.Entries;
                HistoryLoaded = true;
                HistoryMessage = historyResult.Value.IsTruncated ? "Only the first events are shown (history is read in bounded pages)." : null;
            }
            else
            {
                History = [];
                HistoryLoaded = false;
                HistoryMessage = "History could not be loaded. " + RmaErrorText.For(historyResult.Error!);
                ExpireIfUnauthorized(historyResult.Error!);
            }

            var reportResult = await _api.GetReportAsync(caseId, cts.Token).ConfigureAwait(true);
            if (Superseded(cts, caseId))
            {
                return;
            }

            if (reportResult.IsSuccess && reportResult.Value!.Record.CaseId == caseId)
            {
                Report = ServiceReportBuilder.Build(reportResult.Value);
                ReportMessage = null;
            }
            else
            {
                Report = null;
                ReportMessage = reportResult.IsSuccess
                    ? "The server returned a report for another case."
                    : "The report could not be loaded. " + RmaErrorText.For(reportResult.Error!);
                if (!reportResult.IsSuccess)
                {
                    ExpireIfUnauthorized(reportResult.Error!);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // superseded by a newer load or a reset
        }
    }

    private bool Superseded(CancellationTokenSource cts, Guid caseId) => cts.IsCancellationRequested || Current?.CaseId != caseId;

    private void ExpireIfUnauthorized(ApiError error)
    {
        if (error.Kind == ApiErrorKind.Unauthorized)
        {
            _session?.ReportExpired();
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not null && Inputs.Contains(e.PropertyName))
        {
            Refresh();
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        for (var i = 0; i < FindingRows.Count; i++)
        {
            FindingRows[i].Number = i + 1; // each row's accessible names carry its position, so they are unique
        }

        foreach (var row in e.OldItems?.OfType<FindingRowViewModel>() ?? [])
        {
            row.PropertyChanged -= OnRowChanged;
        }

        foreach (var row in e.NewItems?.OfType<FindingRowViewModel>() ?? [])
        {
            row.PropertyChanged += OnRowChanged;
        }

        Refresh();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        foreach (var name in Derived)
        {
            OnPropertyChanged(name);
        }

        StartAssessmentCommand.NotifyCanExecuteChanged();
        AddFindingRowCommand.NotifyCanExecuteChanged();
        RemoveFindingRowCommand.NotifyCanExecuteChanged();
        RemovePendingActionCommand.NotifyCanExecuteChanged();
        SaveDraftCommand.NotifyCanExecuteChanged();
        AddRepairActionCommand.NotifyCanExecuteChanged();
        CompleteEvaluationCommand.NotifyCanExecuteChanged();
    }
}
