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
/// Technical assessment of one registered customer product (SPEC-004). Intake data is read-only; the technician edits findings,
/// diagnosis and a disposition RECOMMENDATION, appends repair actions and completes the technical evaluation. Availability
/// flags only shape the UI: the server decides every rule. There is no approve, release, refund or replace command.
/// </summary>
public sealed partial class RmaAssessmentViewModel : ObservableObject
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(Current), nameof(DiagnosisText), nameof(SelectedDisposition), nameof(RecommendationNotes), nameof(RepairDescription),
        nameof(RepairParts), nameof(RepairMinutesText), nameof(IsBusy), nameof(IsReadOnly),
    ];

    private static readonly string[] Derived =
    [
        nameof(HasCase), nameof(IsCompleted), nameof(CanEdit), nameof(IsDraftDirty), nameof(DraftProblem), nameof(CompleteBlockedReason),
        nameof(RepairProblem), nameof(Report), nameof(Product), nameof(StageText), nameof(SelectedDispositionOption), nameof(NotesCounter),
    ];

    private readonly IRmaAssessmentApi _api;
    private readonly SessionState? _session;
    private readonly IdempotencyKeys _keys = new();
    private CancellationTokenSource? _loadCts;

    public RmaAssessmentViewModel(IRmaAssessmentApi api, SessionState? session = null)
    {
        _api = api;
        _session = session;
        FindingRows.CollectionChanged += OnRowsChanged;
    }

    public static IReadOnlyList<ChoiceOption<RecommendedDisposition>> DispositionOptions { get; } =
        [.. Enum.GetValues<RecommendedDisposition>().Select(d => new ChoiceOption<RecommendedDisposition>(d, d.Label()))];

    public ObservableCollection<FindingRowViewModel> FindingRows { get; } = [];

    [ObservableProperty]
    private RmaAssessment? current;

    [ObservableProperty]
    private string diagnosisText = string.Empty;

    [ObservableProperty]
    private RecommendedDisposition? selectedDisposition;

    [ObservableProperty]
    private string recommendationNotes = string.Empty;

    [ObservableProperty]
    private string repairDescription = string.Empty;

    [ObservableProperty]
    private string repairParts = string.Empty;

    [ObservableProperty]
    private string repairMinutesText = string.Empty;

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

    public bool IsCompleted => Current?.IsCompleted == true;

    public CustomerProductRegistration? Product => Current?.Product;

    public string StageText => Current?.Stage.Label() ?? string.Empty;

    /// <summary>Editing is offered only on an open evaluation the server has not refused. Completed records are read-only.</summary>
    public bool CanEdit => HasCase && !IsCompleted && !IsReadOnly && !IsBusy;

    public ChoiceOption<RecommendedDisposition>? SelectedDispositionOption
    {
        get => DispositionOptions.FirstOrDefault(o => o.Value == SelectedDisposition);
        set => SelectedDisposition = value?.Value;
    }

    public string NotesCounter => $"{RecommendationNotes.Length} / {AssessmentDraft.MaxNotesLength}";

    public bool IsDraftDirty => Current is not null && BuildDraft().Signature() != AssessmentDraft.From(Current).Signature();

    /// <summary>Why the draft cannot be saved as typed, or null. Checked before any request is sent.</summary>
    public string? DraftProblem
    {
        get
        {
            if (FindingRows.Any(r => !r.IsComplete))
            {
                return "Each finding row needs an area and an observation (or remove the row).";
            }

            return RecommendationNotes.Length > AssessmentDraft.MaxNotesLength
                ? $"Recommendation notes are limited to {AssessmentDraft.MaxNotesLength} characters."
                : null;
        }
    }

    /// <summary>Why "Complete technical evaluation" is unavailable, or null. Completion uses the SAVED record only.</summary>
    public string? CompleteBlockedReason
    {
        get
        {
            if (Current is not { } c)
            {
                return null;
            }

            if (c.IsCompleted)
            {
                return "The technical evaluation is completed; the record is read-only.";
            }

            if (IsReadOnly)
            {
                return "The server refused editing for your account on this case.";
            }

            if (IsDraftDirty)
            {
                return "Save the assessment draft first; completion uses the saved record.";
            }

            if (c.Findings.Count == 0 || string.IsNullOrWhiteSpace(c.Diagnosis) || c.Recommendation is null)
            {
                return "Save at least one finding, a diagnosis and a recommended disposition before completing.";
            }

            return null;
        }
    }

    public string? RepairProblem
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RepairDescription))
            {
                return "Describe the action performed.";
            }

            return RepairMinutesText.Length > 0 && ParseMinutes() is null ? "Minutes spent must be a whole number from 0 to 1440, or empty." : null;
        }
    }

    /// <summary>Printable report built from the stored record only; unsaved edits never appear on paper.</summary>
    public ServiceReport? Report => Current is null ? null : ServiceReportBuilder.Build(Current);

    public AssessmentDraft BuildDraft() =>
        new([.. FindingRows.Select(r => r.ToFinding())], DiagnosisText.Trim(), SelectedDisposition, RecommendationNotes.Trim());

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not null && Inputs.Contains(e.PropertyName))
        {
            Refresh();
        }
    }

    /// <summary>Cancels a load in flight, then clears like <see cref="Clear"/>, so a late result cannot reappear.</summary>
    public void Reset()
    {
        _loadCts?.Cancel();
        Clear();
    }

    public void Clear()
    {
        Current = null;
        ReplaceRows([]);
        DiagnosisText = RecommendationNotes = RepairDescription = RepairParts = RepairMinutesText = string.Empty;
        SelectedDisposition = null;
        ErrorMessage = null;
        HasConflict = false;
        IsReadOnly = false;
        _keys.Reset();
    }

    /// <summary>Opens a case. A newer request supersedes an in-flight load; the older result is discarded (latest wins).</summary>
    [RelayCommand]
    public async Task LoadAsync(Guid caseId, CancellationToken ct)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Clear();
        IsLoading = true;
        try
        {
            var result = await _api.GetAssessmentAsync(caseId, cts.Token).ConfigureAwait(true);
            if (!cts.IsCancellationRequested)
            {
                Handle(result, a => Apply(a, keepEdits: false));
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
    }

    [RelayCommand]
    private void CancelLoad() => _loadCts?.Cancel();

    /// <summary>After a stale-version conflict: refresh the server record but keep everything the technician typed.</summary>
    [RelayCommand]
    private async Task ReloadLatestAsync()
    {
        if (Current is { } c)
        {
            await RunAsync(() => _api.GetAssessmentAsync(c.CaseId, default), a => Apply(a, keepEdits: true)).ConfigureAwait(true);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void AddFindingRow() => FindingRows.Add(new FindingRowViewModel());

    [RelayCommand(CanExecute = nameof(CanEditRow))]
    private void RemoveFindingRow(FindingRowViewModel? row)
    {
        if (row is not null)
        {
            FindingRows.Remove(row);
        }
    }

    private bool CanEditRow(FindingRowViewModel? row) => CanEdit;

    private bool CanSaveDraft() => CanEdit && IsDraftDirty && DraftProblem is null;

    [RelayCommand(CanExecute = nameof(CanSaveDraft), AllowConcurrentExecutions = true)]
    private Task SaveDraftAsync()
    {
        if (!CanSaveDraft())
        {
            return Task.CompletedTask;
        }

        var draft = BuildDraft();
        return WriteAsync("draft", draft.Signature(), (etag, key) => _api.SaveDraftAsync(Current!.CaseId, draft, etag, key, default), keepEdits: false, () => { });
    }

    private bool CanAddRepairAction() => CanEdit && RepairProblem is null;

    [RelayCommand(CanExecute = nameof(CanAddRepairAction), AllowConcurrentExecutions = true)]
    private Task AddRepairActionAsync()
    {
        if (!CanAddRepairAction())
        {
            return Task.CompletedTask;
        }

        var input = new RepairActionInput(RepairDescription.Trim(), RepairParts.Trim(), ParseMinutes());
        return WriteAsync(
            "repair",
            $"{input.Description}\n{input.PartsUsed}\n{input.MinutesSpent}",
            (etag, key) => _api.AddRepairActionAsync(Current!.CaseId, input, etag, key, default),
            keepEdits: true, // an appended action must not discard an unsaved draft
            () => RepairDescription = RepairParts = RepairMinutesText = string.Empty);
    }

    private bool CanComplete() => CanEdit && CompleteBlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanComplete), AllowConcurrentExecutions = true)]
    private Task CompleteEvaluationAsync() =>
        !CanComplete()
            ? Task.CompletedTask
            : WriteAsync("complete", string.Empty, (etag, key) => _api.CompleteEvaluationAsync(Current!.CaseId, etag, key, default), keepEdits: false, () => { });

    /// <summary>
    /// One guarded write: the busy flag blocks duplicate submits; the idempotency key is reused only for an identical retry
    /// on the same version; on any failure the technician's input is kept.
    /// </summary>
    private async Task WriteAsync(string operation, string payload, Func<string, string, Task<ApiResult<RmaAssessment>>> call, bool keepEdits, Action clearInput)
    {
        var target = Current!;
        var key = _keys.KeyFor(operation, target.ETag, payload);
        await RunAsync(
            async () =>
            {
                var result = await call(target.ETag, key).ConfigureAwait(true);
                if (result.IsSuccess)
                {
                    _keys.Reset();
                }

                return result;
            },
            assessment =>
            {
                if (Current?.CaseId == assessment.CaseId)
                {
                    clearInput();
                    Apply(assessment, keepEdits);
                }
            }).ConfigureAwait(true);
    }

    private async Task RunAsync(Func<Task<ApiResult<RmaAssessment>>> call, Action<RmaAssessment> onSuccess)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            Handle(await call().ConfigureAwait(true), onSuccess);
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

    private void Handle(ApiResult<RmaAssessment> result, Action<RmaAssessment> onSuccess)
    {
        if (result.IsSuccess)
        {
            ErrorMessage = null;
            HasConflict = false;
            onSuccess(result.Value!);
            return;
        }

        ErrorMessage = RmaErrorText.For(result.Error!);
        switch (result.Error!.Kind)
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

    private void Apply(RmaAssessment assessment, bool keepEdits)
    {
        Current = assessment;
        if (!keepEdits)
        {
            var draft = AssessmentDraft.From(assessment);
            ReplaceRows(draft.Findings.Select(FindingRowViewModel.From));
            DiagnosisText = draft.Diagnosis;
            SelectedDisposition = draft.Disposition;
            RecommendationNotes = draft.RecommendationNotes;
        }

        Refresh();
    }

    private int? ParseMinutes() =>
        int.TryParse(RepairMinutesText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m <= 1440 ? m : null;

    private void ReplaceRows(IEnumerable<FindingRowViewModel> rows)
    {
        foreach (var old in FindingRows)
        {
            old.PropertyChanged -= OnRowChanged; // Clear() raises Reset without OldItems
        }

        FindingRows.Clear();
        foreach (var row in rows)
        {
            FindingRows.Add(row);
        }
    }

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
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

        AddFindingRowCommand.NotifyCanExecuteChanged();
        RemoveFindingRowCommand.NotifyCanExecuteChanged();
        SaveDraftCommand.NotifyCanExecuteChanged();
        AddRepairActionCommand.NotifyCanExecuteChanged();
        CompleteEvaluationCommand.NotifyCanExecuteChanged();
    }
}
