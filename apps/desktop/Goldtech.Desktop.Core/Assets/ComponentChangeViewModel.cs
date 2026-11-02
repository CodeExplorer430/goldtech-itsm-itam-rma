using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// The single component-change form of one open repair record. Removal and installation are submitted as one command with
/// If-Match and an Idempotency-Key. The busy flag blocks duplicate submits; a stale version keeps the input and offers a
/// reload; a 403 makes the form read-only; a server rejection shows its reason and nothing is recorded. Hints never block.
/// </summary>
public sealed partial class ComponentChangeViewModel : ObservableObject
{
    private static readonly HashSet<string> Inputs =
    [
        nameof(RemovedCategory), nameof(RemovedSerial), nameof(RemovedCondition), nameof(InstalledCategory), nameof(InstalledSerial),
        nameof(Slot), nameof(Notes), nameof(IsBusy), nameof(IsReadOnly), nameof(Repair),
    ];

    private readonly IAssetRepairApi _api;
    private readonly Action<ApiError> _onError;
    private readonly Func<Task> _refreshAsset;
    private readonly IdempotencyKeys _keys = new();

    public ComponentChangeViewModel(
        IAssetRepairApi api, RepairRecord repair, IReadOnlyList<InstalledComponent> installed, Action<ApiError> onError, Func<Task> refreshAsset)
    {
        _api = api;
        Repair = repair;
        InstalledComponents = installed;
        _onError = onError;
        _refreshAsset = refreshAsset;
        Verification.CollectionChanged += OnVerificationChanged;
    }

    /// <summary>Current parts of the asset, for pre-filling the removed part. The server still validates it.</summary>
    public IReadOnlyList<InstalledComponent> InstalledComponents { get; }

    public ObservableCollection<VerificationEntryViewModel> Verification { get; } = [];

    [ObservableProperty]
    private RepairRecord repair = null!;

    [ObservableProperty]
    private InstalledComponent? selectedInstalledComponent;

    [ObservableProperty]
    private string removedCategory = string.Empty;

    [ObservableProperty]
    private string removedSerial = string.Empty;

    [ObservableProperty]
    private string removedCondition = string.Empty;

    [ObservableProperty]
    private string installedCategory = string.Empty;

    [ObservableProperty]
    private string installedSerial = string.Empty;

    [ObservableProperty]
    private string slot = string.Empty;

    [ObservableProperty]
    private string notes = string.Empty;

    [ObservableProperty]
    private bool isBusy;

    [ObservableProperty]
    private bool isReadOnly;

    [ObservableProperty]
    private bool hasConflict;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? statusMessage;

    public string Header => $"Repair {Repair.ShortId} · ticket {Repair.TicketId.ToString("N")[..8]} · asset {Repair.Asset}";

    public bool CanEdit => !IsReadOnly && !IsBusy && Repair.Status == RepairStatus.Open;

    /// <summary>Non-authoritative hint. It never blocks the submission; the server decides compatibility.</summary>
    public string? CategoryHint =>
        !string.IsNullOrWhiteSpace(RemovedCategory) && !string.IsNullOrWhiteSpace(InstalledCategory)
        && !string.Equals(RemovedCategory.Trim(), InstalledCategory.Trim(), StringComparison.OrdinalIgnoreCase)
            ? "Hint only: the removed and installed categories differ. The server decides whether this change is allowed."
            : null;

    /// <summary>Why the form cannot be submitted yet (input completeness only), or null.</summary>
    public string? BlockedReason
    {
        get
        {
            if (IsReadOnly)
            {
                return "Read-only: the server refused component changes for your account on this repair.";
            }

            if (Repair.Status != RepairStatus.Open)
            {
                return "This repair record is not open.";
            }

            string?[] required = [Slot, RemovedCategory, RemovedSerial, RemovedCondition, InstalledCategory, InstalledSerial];
            if (required.Any(string.IsNullOrWhiteSpace))
            {
                return "Enter the slot, the removed part (category, serial, condition or reason) and the installed part (category, serial).";
            }

            var index = Verification.ToList().FindIndex(v => !v.IsBlank && !v.IsComplete);
            return index < 0 ? null : $"Complete or remove verification entry {index + 1}: it needs a check, a result you observed and evidence.";
        }
    }

    partial void OnSelectedInstalledComponentChanged(InstalledComponent? value)
    {
        if (value is null)
        {
            return;
        }

        Slot = value.Slot;
        RemovedCategory = value.Category;
        RemovedSerial = value.Serial;
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not null && Inputs.Contains(e.PropertyName))
        {
            Refresh();
        }
    }

    [RelayCommand]
    private void AddVerification()
    {
        if (CanEdit)
        {
            Verification.Add(new VerificationEntryViewModel());
        }
    }

    [RelayCommand]
    private void RemoveVerification(VerificationEntryViewModel? entry)
    {
        if (entry is not null && CanEdit)
        {
            Verification.Remove(entry);
        }
    }

    private bool CanSubmit() => CanEdit && BlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanSubmit), AllowConcurrentExecutions = true)]
    private async Task SubmitAsync()
    {
        if (!CanSubmit())
        {
            return; // a second click while busy sends nothing
        }

        var change = BuildChange();
        var target = Repair;
        var key = _keys.KeyFor("component-change", target.ETag, change.Signature);
        IsBusy = true;
        StatusMessage = null;
        try
        {
            var result = await _api.RecordComponentChangeAsync(target.Id, change, target.ETag, key, default).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                Fail(result.Error!);
                return;
            }

            _keys.Reset();
            Repair = result.Value!;
            ErrorMessage = null;
            HasConflict = false;
            ClearInput();
            StatusMessage = "Component change recorded by the server. History below is refreshed from the server.";
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Cancelled.";
        }
        finally
        {
            IsBusy = false;
        }

        await _refreshAsset().ConfigureAwait(true);
    }

    /// <summary>After a stale-version conflict: read the latest repair version but keep everything the user typed.</summary>
    [RelayCommand]
    private async Task ReloadLatestAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _api.GetRepairAsync(Repair.Id, default).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                Fail(result.Error!);
                return;
            }

            Repair = result.Value!;
            HasConflict = false;
            ErrorMessage = null;
        }
        finally
        {
            IsBusy = false;
        }

        await _refreshAsset().ConfigureAwait(true);
    }

    private ComponentChange BuildChange() => new(
        new RemovedPart(RemovedCategory.Trim(), RemovedSerial.Trim(), RemovedCondition.Trim()),
        new InstalledPart(InstalledCategory.Trim(), InstalledSerial.Trim()),
        Slot.Trim(),
        Notes.Trim(),
        [.. Verification.Where(v => v.IsComplete).Select(v => v.ToFact())]);

    private void Fail(ApiError error)
    {
        ErrorMessage = AssetRepairMessages.For(error);
        switch (error.Kind)
        {
            case ApiErrorKind.Forbidden:
                IsReadOnly = true;
                break;
            case ApiErrorKind.StaleVersion:
                HasConflict = true;
                break;
        }

        _onError(error);
    }

    private void ClearInput()
    {
        SelectedInstalledComponent = null;
        RemovedCategory = RemovedSerial = RemovedCondition = InstalledCategory = InstalledSerial = Slot = Notes = string.Empty;
        Verification.Clear();
    }

    private void OnVerificationChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var item in e.NewItems?.OfType<VerificationEntryViewModel>() ?? [])
        {
            item.PropertyChanged += (_, _) => Refresh();
        }

        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CategoryHint));
        OnPropertyChanged(nameof(BlockedReason));
        OnPropertyChanged(nameof(Header));
        SubmitCommand.NotifyCanExecuteChanged();
    }
}
