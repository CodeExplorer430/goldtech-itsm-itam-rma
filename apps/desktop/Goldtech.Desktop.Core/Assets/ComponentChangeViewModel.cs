using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// The component-change form of one asset the signed-in technician is assigned to. A change removes an installed part, installs
/// a new one into a slot, or does both in one atomic call, guarded by the asset's ETag (<c>If-Match</c>) and an Idempotency-Key.
/// The removed part's condition and the technician's verification facts are folded into the one <c>notes</c> field as a labelled
/// block that is previewed before commit. The busy flag blocks duplicate submits; a stale version keeps the input and offers a
/// reload; a 403 makes the form read-only; a rejection shows its reason and nothing is recorded. Hints never block.
/// </summary>
public sealed partial class ComponentChangeViewModel : ObservableObject
{
    private const int CategoryMax = 100;
    private const int SerialMax = 200;
    private const int SlotMax = 100;

    private static readonly HashSet<string> Inputs =
    [
        nameof(SelectedRemoval), nameof(RemovedCondition), nameof(InstalledCategory), nameof(InstalledSerial), nameof(Slot), nameof(Notes),
        nameof(IsBusy), nameof(IsReadOnly), nameof(ReadOnlyReason), nameof(Asset), nameof(InstalledComponents),
    ];

    private readonly IAssetRepairApi _api;
    private readonly Action<ApiError, long> _onError;
    private readonly Func<Task> _refreshAsset;
    private readonly SessionState? _session;
    private readonly IdempotencyKeys _keys = new();
    private CancellationTokenSource _sessionScope = new();
    private string? _autoSlot;
    private bool _switchBlocked;

    public ComponentChangeViewModel(
        IAssetRepairApi api, InternalAsset asset, IReadOnlyList<InstalledComponent> installed, Action<ApiError, long> onError, Func<Task> refreshAsset,
        SessionState? session = null, IReadOnlyList<ComponentChangeRecord>? records = null)
    {
        _records = records ?? [];
        _session = session;
        _api = api;
        Asset = asset;
        InstalledComponents = installed;
        _onError = onError;
        _refreshAsset = refreshAsset;
        Verification.CollectionChanged += OnVerificationChanged;
    }

    public ObservableCollection<VerificationEntryViewModel> Verification { get; } = [];

    [ObservableProperty]
    private InternalAsset asset = null!;

    /// <summary>Current parts of the asset: the choices for the part to remove. The server still validates the choice.</summary>
    [ObservableProperty]
    private IReadOnlyList<InstalledComponent> installedComponents = [];

    [ObservableProperty]
    private InstalledComponent? selectedRemoval;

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
    private string readOnlyReason = "the server refused component changes for your account on this asset.";

    /// <summary>True when the server answered that the input needs a fresh read (stale version, part gone, slot or concurrency conflict).</summary>
    [ObservableProperty]
    private bool hasConflict;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private string? statusMessage;

    public string Header => $"Asset {Asset.ServiceTag} · version {Asset.Version}";

    public bool HasRemoval => SelectedRemoval is not null;

    public bool CanEdit => !IsReadOnly && !IsBusy;

    /// <summary>
    /// True while the form holds input that has not been committed: a part chosen to remove, a condition, a new part, a slot the
    /// user typed (a slot filled in automatically from the removal does not count), notes, or a verification row with any content.
    /// A dirty form is never replaced silently: the root keeps it until it is committed or discarded.
    /// </summary>
    public bool IsDirty =>
        SelectedRemoval is not null
        || HasText(RemovedCondition) || HasText(InstalledCategory) || HasText(InstalledSerial) || HasText(Notes)
        || (HasText(Slot) && Slot != _autoSlot)
        || Verification.Any(v => !v.IsBlank);

    /// <summary>Shown beside the discard button after the user tried to open another asset while this form held input.</summary>
    public string? SwitchBlockedNotice => _switchBlocked && IsDirty ? AssetRepairMessages.SaveOrDiscardFirst : null;

    /// <summary>The exact note that will be recorded with the change (plain text). Shown to the user before commit.</summary>
    public string NotesPreview => BuildNotes();

    public string NotesCounter => ComponentChangeNotes.Counter(NotesPreview.Length);

    public bool NotesTooLong => NotesPreview.Length > ComponentChangeNotes.MaxLength;

    /// <summary>Non-authoritative hint. It never blocks the submission; the server decides compatibility.</summary>
    public string? CategoryHint =>
        SelectedRemoval is { } removed && !string.IsNullOrWhiteSpace(InstalledCategory)
        && !string.Equals(removed.Category.Trim(), InstalledCategory.Trim(), StringComparison.OrdinalIgnoreCase)
            ? "Hint only: the removed and installed categories differ. The server decides whether this change is allowed."
            : null;

    /// <summary>Non-authoritative hint: another part seems to occupy the target slot. The server decides.</summary>
    public string? SlotHint =>
        !string.IsNullOrWhiteSpace(InstalledCategory)
        && InstalledComponents.FirstOrDefault(c => c.InstallationId != SelectedRemoval?.InstallationId
            && string.Equals(c.Slot, Slot.Trim(), StringComparison.OrdinalIgnoreCase)) is { } occupant
            ? $"Hint only: slot {occupant.Slot} currently holds {occupant.Category}. Remove it in the same change, or the server will refuse with an occupied-slot error."
            : null;

    /// <summary>Why the form cannot be submitted yet (input completeness only), or null.</summary>
    public string? BlockedReason
    {
        get
        {
            if (IsReadOnly)
            {
                return $"Read-only: {ReadOnlyReason}";
            }

            var installs = !string.IsNullOrWhiteSpace(InstalledCategory);
            if (SelectedRemoval is null && !installs)
            {
                return string.IsNullOrWhiteSpace(InstalledSerial)
                    ? "Choose the part to remove, enter the part to install, or both."
                    : "Enter the category of the part to install.";
            }

            if (SelectedRemoval is not null && string.IsNullOrWhiteSpace(RemovedCondition))
            {
                return "Enter the condition of the removed part or the reason for removing it.";
            }

            if (installs && string.IsNullOrWhiteSpace(Slot))
            {
                return "Enter the slot the installed part goes into.";
            }

            if (InstalledCategory.Trim().Length > CategoryMax || InstalledSerial.Trim().Length > SerialMax || Slot.Trim().Length > SlotMax)
            {
                return $"Category and slot are limited to {CategoryMax} characters and the serial to {SerialMax}.";
            }

            var index = Verification.ToList().FindIndex(v => !v.IsBlank && !v.IsComplete);
            if (index >= 0)
            {
                return $"Complete or remove verification entry {index + 1}: it needs a check, a result you observed and evidence.";
            }

            return NotesTooLong
                ? $"The recorded note would be {NotesPreview.Length} characters; the server accepts at most {ComponentChangeNotes.MaxLength}. Shorten the condition, verification or notes text."
                : null;
        }
    }

    partial void OnSelectedRemovalChanged(InstalledComponent? value)
    {
        if (value is not null && (string.IsNullOrWhiteSpace(Slot) || Slot == _autoSlot))
        {
            // Replacing a part usually reuses its slot. Never overwrite a slot the user typed themselves.
            Slot = _autoSlot = value.Slot;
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

    /// <summary>
    /// Takes a newer read of the asset, its parts and its change records. Input is kept, unless the records show that the
    /// unanswered change it holds was recorded after all; an older read never replaces a newer one.
    /// </summary>
    public void Update(InternalAsset fresh, IReadOnlyList<InstalledComponent> installed, IReadOnlyList<ComponentChangeRecord>? records = null)
    {
        if (fresh.Id != Asset.Id || fresh.Version < Asset.Version)
        {
            return;
        }

        var unanswered = IsUnansweredInput; // read before the part list changes under the input
        _records = records ?? _records;
        if (Landed())
        {
            _unanswered = null;
            if (unanswered)
            {
                unanswered = false;
                _keys.Reset();
                ClearInput();
                StatusMessage = "The latest records show that the change was recorded. Nothing needs to be sent again.";
            }
        }

        var keep = SelectedRemoval?.InstallationId;
        Asset = fresh;
        InstalledComponents = installed;
        SelectedRemoval = null; // the list was replaced: re-select by installation id so a ComboBox reset cannot drop the choice
        if (keep is { } id)
        {
            SelectedRemoval = installed.FirstOrDefault(c => c.InstallationId == id);
            if (SelectedRemoval is null)
            {
                const string gone = "The part you chose to remove is no longer installed on this asset. Choose again.";
                ErrorMessage = unanswered ? $"{_unanswered!.Warning} {gone}" : gone;
                HasConflict |= unanswered;
                return;
            }
        }

        HasConflict = false;
        ErrorMessage = null;
    }

    /// <summary>The root refused to open another asset because this form is dirty. Makes the form say why, next to the discard button.</summary>
    public void NoteSwitchBlocked()
    {
        _switchBlocked = true;
        OnPropertyChanged(nameof(SwitchBlockedNotice));
    }

    /// <summary>The root decided this asset is no longer writable by the user (for example it was reassigned). Input stays visible.</summary>
    public void MarkReadOnly(string reason)
    {
        ReadOnlyReason = reason;
        IsReadOnly = true;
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

    private bool CanDiscard() => IsDirty && !IsBusy;

    /// <summary>
    /// Drops everything typed so far (also on a read-only form, whose input can never be committed). The asset and its ETag stay,
    /// and the idempotency key is kept: re-entering identical content after an unknown outcome is still a safe replay.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void Discard()
    {
        _unanswered = null;
        ClearInput();
        HasConflict = false;
        ErrorMessage = null;
        StatusMessage = null;
    }

    [RelayCommand]
    private void ClearRemoval()
    {
        if (CanEdit)
        {
            SelectedRemoval = null;
            RemovedCondition = string.Empty;
        }
    }

    /// <summary>Cancels any in-flight write or reload and clears busy state when the session ends while keeping unsaved input.</summary>
    internal void ResetTransientActivity()
    {
        _sessionScope.Cancel();
        _sessionScope = new CancellationTokenSource();
        IsBusy = false;
    }

    private bool IsSessionActive => _session?.IsSignedIn ?? true;

    private bool IsCurrentSession(long sessionGen) => _session is null || _session.IsCurrentSession(sessionGen);

    private bool CanSubmit() => IsSessionActive && CanEdit && BlockedReason is null;

    [RelayCommand(CanExecute = nameof(CanSubmit), AllowConcurrentExecutions = true)]
    private async Task SubmitAsync()
    {
        var sessionGen = _session?.Generation ?? 0;
        if (!CanSubmit() || !IsCurrentSession(sessionGen))
        {
            return; // a second click while busy sends nothing
        }

        var ct = _sessionScope.Token;
        var change = BuildChange();
        var target = Asset;
        var etag = RetryETag(change) ?? target.ETag;
        var key = _keys.KeyFor("component-change", etag, change.Signature);
        IsBusy = true;
        StatusMessage = null;
        try
        {
            var result = await _api.RecordComponentChangeAsync(target.Id, change, etag, key, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || !IsCurrentSession(sessionGen))
            {
                return;
            }

            if (!result.IsSuccess)
            {
                Fail(result.Error!, sessionGen);
                Remember(result.Error!, change, etag);
                return;
            }

            _unanswered = null;
            _keys.Reset();
            if (result.Value!.Version >= Asset.Version)
            {
                Asset = result.Value; // the response carries the new ETag; a replayed answer may be older than a later read
            }
            ErrorMessage = null;
            HasConflict = false;
            ClearInput();
            StatusMessage = "Component change recorded by the server. The lists below are refreshed from the server.";
        }
        catch (OperationCanceledException)
        {
            if (!ct.IsCancellationRequested && IsCurrentSession(sessionGen))
            {
                ErrorMessage = "Cancelled.";
            }
        }
        finally
        {
            if (_session is null || _session.Generation == sessionGen)
            {
                IsBusy = false;
            }
        }

        if (!ct.IsCancellationRequested && IsCurrentSession(sessionGen))
        {
            await _refreshAsset().ConfigureAwait(true);
        }
    }

    private ComponentChange BuildChange()
    {
        var installs = !string.IsNullOrWhiteSpace(InstalledCategory);
        var serial = string.IsNullOrWhiteSpace(InstalledSerial) ? null : InstalledSerial.Trim();
        return new ComponentChange(
            SelectedRemoval?.InstallationId,
            installs ? new NewComponentPart(InstalledCategory.Trim(), serial) : null,
            installs ? Slot.Trim() : null,
            BuildNotes());
    }

    private string BuildNotes() => ComponentChangeNotes.Compose(
        SelectedRemoval,
        RemovedCondition,
        InstalledCategory,
        InstalledSerial,
        Slot.Trim(),
        [.. Verification.Where(v => v.IsComplete).Select(v => v.ToFact())],
        Notes);

    private void Fail(ApiError error, long sessionGen, bool write = true)
    {
        ErrorMessage = AssetRepairMessages.For(error, write);
        if (write && error.ForWrite().Code == ApiError.OutcomeUnknownCode)
        {
            HasConflict = true; // offers "Reload latest"
        }

        switch (error.Kind, error.Code)
        {
            case (ApiErrorKind.Forbidden, _):
                MarkReadOnly("the server refused component changes for your account on this asset.");
                break;
            case (ApiErrorKind.StaleVersion, _):
            case (ApiErrorKind.NotFound, "installation_not_found"):
            case (ApiErrorKind.Rejected, "occupied_slot" or "unique_conflict"):
                HasConflict = true;
                break;
            case (ApiErrorKind.NotFound, _):
                MarkReadOnly("the asset is not available to you any more.");
                break;
        }

        _onError(error, sessionGen);
    }

    private void ClearInput()
    {
        SelectedRemoval = null;
        RemovedCondition = InstalledCategory = InstalledSerial = Slot = Notes = string.Empty;
        _autoSlot = null;
        _switchBlocked = false;
        Verification.Clear();
        Refresh();
    }

    private void OnVerificationChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var item in e.NewItems?.OfType<VerificationEntryViewModel>() ?? [])
        {
            item.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(VerificationEntryViewModel.Number))
                {
                    Refresh();
                }
            };
        }

        // Rows are announced by number ("Verification check 2"), so the numbers always follow the visible order.
        for (var i = 0; i < Verification.Count; i++)
        {
            Verification[i].Number = i + 1;
        }

        Refresh();
    }

    private static bool HasText(string value) => !string.IsNullOrWhiteSpace(value);

    private void Refresh()
    {
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(HasRemoval));
        OnPropertyChanged(nameof(CategoryHint));
        OnPropertyChanged(nameof(SlotHint));
        OnPropertyChanged(nameof(BlockedReason));
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(SwitchBlockedNotice));
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(NotesPreview));
        OnPropertyChanged(nameof(NotesCounter));
        OnPropertyChanged(nameof(NotesTooLong));
        SubmitCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
        ShowUnanswered();
    }
}
