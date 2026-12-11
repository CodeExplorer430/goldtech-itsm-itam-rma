using System.ComponentModel;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Root view model of the RMA module: the service cases the server lets the signed-in user see (a technician sees only assigned
/// cases), a local filter over the loaded cases, and the assessment of the opened case. WPF never registers, assigns, releases
/// or returns products; Web owns intake and return.
/// </summary>
public sealed partial class RmaWorkbenchViewModel : ObservableObject, IModuleReset, IModuleUnsavedInput
{
    public const string BoundaryNotice =
        "Customer or retailer product under RMA. Not Goldtech IT infrastructure: no internal asset tag, custody or asset history. "
        + "Intake, assignment, release and return are handled by Web staff; approvals and signatures are on paper outside this app.";

    public const string DemoNotice = "DEMO: synthetic RMA fixtures. Nothing here reaches a server or a real customer record.";

    private readonly IRmaAssessmentApi _api;
    private readonly SessionState? _session;
    private readonly List<RmaCaseSummary> _loaded = [];
    private CancellationTokenSource? _refreshCts;
    private bool _truncated;
    private bool _reverting;
    private bool _listFailed;

    public RmaWorkbenchViewModel(IRmaAssessmentApi api, bool isDemo, SessionState? session = null)
    {
        _api = api;
        _session = session;
        IsDemo = isDemo;
        Assessment = new RmaAssessmentViewModel(api, session);
        Assessment.PropertyChanged += OnAssessmentChanged;
        if (session is not null)
        {
            // Signing in makes a pending load possible; signing out (or expiry) must not trigger one.
            session.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(SessionState.IsSignedIn))
                {
                    return;
                }

                if (session.IsSignedIn)
                {
                    if (_listFailed)
                    {
                        // A list that could not be read is not "no cases": ask for it again in the new session.
                        _listFailed = false;
                        ListMessage = null;
                        HasLoaded = false;
                    }
                }
                else
                {
                    _refreshCts?.Cancel();
                    IsLoadingList = false;
                }

                OnPropertyChanged(nameof(NeedsInitialLoad));
            };
        }
    }

    public bool IsDemo { get; }

    public string Notice => IsDemo ? DemoNotice : string.Empty;

    public RmaAssessmentViewModel Assessment { get; }

    /// <summary>The loaded cases that match <see cref="Query"/>: open work first, then by case number (oldest first).</summary>
    public ObservableCollection<RmaCaseSummary> Results { get; } = [];

    /// <summary>
    /// True while no list load was attempted for the signed-in user (first use, or after <see cref="Reset"/> for a user switch).
    /// The view loads whenever this becomes true while it is shown. Never true while nobody is signed in.
    /// </summary>
    public bool NeedsInitialLoad => !HasLoaded && !IsLoadingList && (_session?.IsSignedIn ?? true);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsInitialLoad))]
    private bool hasLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsInitialLoad))]
    private bool isLoadingList;

    [ObservableProperty]
    private string query = string.Empty;

    [ObservableProperty]
    private string? listMessage;

    [ObservableProperty]
    private RmaCaseSummary? selectedResult;

    partial void OnQueryChanged(string value) => ApplyFilter();

    /// <summary>Loads the visible cases (bounded paging). A newer refresh supersedes an in-flight one (latest wins).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshAsync(CancellationToken ct)
    {
        var sessionGen = _session?.Generation ?? 0;
        if (_session is not null && !_session.IsCurrentSession(sessionGen))
        {
            return;
        }

        _refreshCts?.Cancel();
        var cts = _refreshCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IsLoadingList = true;
        try
        {
            var result = await _api.ListCasesAsync(cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested || result.Error?.Kind == ApiErrorKind.StaleSession
                || (_session is not null && !_session.IsCurrentSession(sessionGen)))
            {
                return; // superseded; after a stale 401 an unloaded list stays unloaded, so the view asks again
            }

            if (!result.IsSuccess)
            {
                if (result.Error!.Kind == ApiErrorKind.Unauthorized && _session is not null && !_session.ReportExpiredIfCurrent(sessionGen))
                {
                    return;
                }

                _listFailed = true;
                _loaded.Clear();
                _truncated = false;
                HasLoaded = true;
                ApplyFilter();
                ListMessage = RmaErrorText.For(result.Error);
                return;
            }

            _listFailed = false;
            _loaded.Clear();
            _truncated = false;
            HasLoaded = true;
            _loaded.AddRange(result.Value!.Items.Select(RmaCaseSummary.From));
            _truncated = result.Value.IsTruncated;
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            // superseded or cancelled: the newer refresh owns the list
        }
        finally
        {
            if (ReferenceEquals(_refreshCts, cts) && (_session is null || _session.Generation == sessionGen))
            {
                IsLoadingList = false;
            }
        }
    }

    [RelayCommand]
    private Task OpenCaseAsync(RmaCaseSummary? summary) =>
        summary is null ? Task.CompletedTask : Assessment.LoadCommand.ExecuteAsync(summary.CaseId);

    /// <summary>
    /// Moving through the result list must not silently discard unsaved work: with a dirty draft the selection snaps back and
    /// the user is told to save or discard first.
    /// </summary>
    partial void OnSelectedResultChanged(RmaCaseSummary? oldValue, RmaCaseSummary? newValue)
    {
        if (_reverting || newValue is null)
        {
            return;
        }

        if ((Assessment.HasUnsavedInput || Assessment.IsWriting) && Assessment.Current?.CaseId != newValue.CaseId)
        {
            ListMessage = Assessment.IsWriting
                ? StillSavingMessage
                : "Save or discard the open case's unsaved changes before opening another case.";
            Select(oldValue);
            return;
        }

        OpenCaseCommand.Execute(newValue);
    }

    public bool HasUnsavedInput => Assessment.HasUnsavedInput;

    /// <summary>Drops cases, the open case and any unsaved draft; cancels in-flight work (sign-out or user switch).</summary>
    public void Reset()
    {
        _refreshCts?.Cancel();
        _loaded.Clear();
        _truncated = false;
        _listFailed = false;
        HasLoaded = false;
        IsLoadingList = false;
        Select(null);
        Results.Clear();
        Query = string.Empty;
        ListMessage = null;
        Assessment.Reset();
    }

    private void Select(RmaCaseSummary? summary)
    {
        _reverting = true;
        SelectedResult = summary;
        _reverting = false;
    }

    /// <summary>Keeps the list row in step with the server record after a start, save or complete.</summary>
    private const string StillSavingMessage = "The open case is still being saved. Wait for the answer before opening another case.";

    private void OnAssessmentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RmaAssessmentViewModel.IsWriting) && !Assessment.IsWriting && ListMessage == StillSavingMessage)
        {
            ListMessage = null;
        }

        if (e.PropertyName != nameof(RmaAssessmentViewModel.Current) || Assessment.Current is not { } current)
        {
            return;
        }

        var index = _loaded.FindIndex(s => s.CaseId == current.CaseId);
        if (index >= 0 && _loaded[index] != RmaCaseSummary.From(current))
        {
            _loaded[index] = RmaCaseSummary.From(current);
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        var open = Assessment.Current?.CaseId;
        var q = Query.Trim();
        var matches = _loaded
            .Where(s => q.Length == 0
                || s.Reference.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.SerialNumber.Contains(q, StringComparison.OrdinalIgnoreCase)
                || s.Model.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => StageOrder(s.Stage))
            .ThenBy(s => s.Number)
            .ToList();

        Results.Clear();
        foreach (var match in matches)
        {
            Results.Add(match);
        }

        Select(open is { } id ? Results.FirstOrDefault(s => s.CaseId == id) : null);
        ListMessage = !HasLoaded
            ? null
            : _loaded.Count == 0
                ? "No service cases are visible to your account."
                : matches.Count == 0
                    ? "No loaded service case matches that reference, serial or model."
                    : null;
        if (_truncated)
        {
            ListMessage = (ListMessage is null ? string.Empty : ListMessage + " ") + "Only the oldest cases are loaded (bounded paging); narrow the list in Web.";
        }
    }

    private static int StageOrder(CaseStage stage) => stage switch
    {
        CaseStage.Assessing => 0,
        CaseStage.Assigned => 1,
        CaseStage.Received => 2,
        CaseStage.Assessed => 3,
        CaseStage.Released => 4,
        _ => 5,
    };
}
