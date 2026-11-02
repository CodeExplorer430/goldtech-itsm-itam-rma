using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Root view model of the RMA module: read-only lookup of registered customer product service cases plus the assessment of
/// the opened case. WPF never registers, receives or releases products; Web owns intake and return.
/// </summary>
public sealed partial class RmaWorkbenchViewModel : ObservableObject, Goldtech.Desktop.Core.Modules.IModuleReset
{
    public const string BoundaryNotice =
        "Customer or retailer product under RMA. Not Goldtech IT infrastructure: no internal asset tag, custody or asset history. "
        + "Intake, release and return are handled by the Web RMA custodian; approvals and signatures are on paper outside this app.";

    private readonly IRmaAssessmentApi _api;
    private readonly SessionState? _session;
    private CancellationTokenSource? _searchCts;

    public RmaWorkbenchViewModel(IRmaAssessmentApi api, bool isDemo, SessionState? session = null)
    {
        _api = api;
        _session = session;
        IsDemo = isDemo;
        Assessment = new RmaAssessmentViewModel(api, session);
    }

    public bool IsDemo { get; }

    public string Notice => IsDemo
        ? "DEMO: synthetic RMA fixtures. The RMA API is proposed (issue 9) and not published; nothing here reaches a server."
        : string.Empty;

    public RmaAssessmentViewModel Assessment { get; }

    public ObservableCollection<RmaCaseSummary> Results { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SearchCommand))]
    private string query = string.Empty;

    [ObservableProperty]
    private bool isSearching;

    [ObservableProperty]
    private string? searchMessage;

    [ObservableProperty]
    private RmaCaseSummary? selectedResult;

    private bool CanSearch() => !string.IsNullOrWhiteSpace(Query);

    /// <summary>Lookup by case reference or product serial. A newer search supersedes an in-flight one (latest wins).</summary>
    [RelayCommand(CanExecute = nameof(CanSearch))]
    private async Task SearchAsync(CancellationToken ct)
    {
        if (!CanSearch())
        {
            return;
        }

        _searchCts?.Cancel();
        var cts = _searchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IsSearching = true;
        try
        {
            var result = await _api.FindCasesAsync(Query.Trim(), cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            Results.Clear();
            if (!result.IsSuccess)
            {
                if (result.Error!.Kind == ApiErrorKind.Unauthorized)
                {
                    _session?.ReportExpired();
                }

                SearchMessage = RmaErrorText.For(result.Error);
                return;
            }

            foreach (var hit in result.Value!)
            {
                Results.Add(hit);
            }

            SearchMessage = Results.Count == 0 ? "No registered service case matches that reference or serial." : null;
        }
        catch (OperationCanceledException)
        {
            // superseded or cancelled: the newer search owns the result list
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                IsSearching = false;
            }
        }
    }

    [RelayCommand]
    private Task OpenCaseAsync(RmaCaseSummary? summary) =>
        summary is null ? Task.CompletedTask : Assessment.LoadCommand.ExecuteAsync(summary.CaseId);

    private bool _reverting;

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

        if (Assessment.IsDraftDirty)
        {
            SearchMessage = "Save or discard the open case draft before opening another case.";
            _reverting = true;
            SelectedResult = oldValue;
            _reverting = false;
            return;
        }

        OpenCaseCommand.Execute(newValue);
    }

    /// <summary>Drops results, the open case and any unsaved draft; cancels in-flight work (sign-out or user switch).</summary>
    public void Reset()
    {
        _searchCts?.Cancel();
        _reverting = true;
        SelectedResult = null;
        _reverting = false;
        Results.Clear();
        Query = string.Empty;
        SearchMessage = null;
        Assessment.Reset();
    }
}
