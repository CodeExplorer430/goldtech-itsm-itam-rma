using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>SPEC-005 editor states. <see cref="Failed"/> means the AI part failed; the manual editor still works in it.</summary>
public enum AiDraftEditorState
{
    Idle,
    Requesting,
    Suggested,
    NeedsClarification,
    Editing,
    Accepted,
    Discarded,
    Failed,
}

public enum AiDraftOutcome
{
    Accepted,
    Discarded,
}

/// <summary>
/// Contextual AI-assisted documentation editor (SPEC-005). Human-reviewed drafting only: the user explicitly asks for a
/// suggestion, reviews it beside the read-only original, edits it, and either discards it or accepts it after confirming the
/// facts. The AI call writes nothing. Accept goes only through the host record's normal authorized save, injected as a
/// delegate, exactly once. Text is kept in memory only and never logged or put in messages.
/// </summary>
public sealed partial class AiDraftEditorViewModel : ObservableObject
{
    private static readonly HashSet<string> Inputs =
        [nameof(State), nameof(WorkingText), nameof(ProposalText), nameof(FactsConfirmed), nameof(IsSaving), nameof(ExternalConsent)];

    private readonly IAiDraftApi _api;
    private readonly Func<string, DraftOrigin?, CancellationToken, Task<ApiError?>> _saveAccepted;
    private readonly SessionState? _session;
    private CancellationTokenSource? _requestCts;
    private CancellationTokenSource _saveScope = new();
    private int _requestSeq;
    private bool _settingText;
    private string? _manualText;

    /// <param name="api">Draft port. Only called when <paramref name="capability"/> is usable.</param>
    /// <param name="capability">AI capability from the catalog. When unavailable the editor is manual-only and says why.</param>
    /// <param name="context">The record, task, original text snapshot, record version and locked application fields.</param>
    /// <param name="saveAccepted">
    /// The record's normal authorized save (ETag and idempotency key). It receives the text and the draft origin to record with it
    /// (null when the text is not an accepted AI draft) and returns null when saved.
    /// </param>
    public AiDraftEditorViewModel(IAiDraftApi api, ModuleCapability capability, AiDraftContext context, Func<string, DraftOrigin?, CancellationToken, Task<ApiError?>> saveAccepted, SessionState? session = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(capability);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(saveAccepted);
        _api = api;
        _saveAccepted = saveAccepted;
        _session = session;
        Capability = capability;
        Context = context;
        SourceVersion = context.SourceVersion;
        SetText(context.OriginalText);
        if (capability.IsUsable)
        {
            ProcessingCheck = CheckProcessingAsync();
        }
    }

    /// <summary>Raised once when the user accepts (after a successful save) or discards. The host closes the panel.</summary>
    public event EventHandler<AiDraftOutcome>? Finished;

    public AiDraftContext Context { get; }

    public ModuleCapability Capability { get; }

    /// <summary>Read-only. The editor never changes it.</summary>
    public string OriginalText => Context.OriginalText;

    public IReadOnlyList<LockedField> LockedFields => Context.LockedFields;

    public bool HasLockedFields => LockedFields.Count > 0;

    public string Heading => Context.Task == AiDraftTask.DraftReportNarrative ? "Draft report narrative" : "Refine work log wording";

    public bool IsAiAvailable => Capability.IsUsable && _processing is not { Enabled: false };

    public bool IsDemo => Capability.State == CapabilityState.Demo;

    public string? UnavailableReason => IsAiAvailable ? null : Capability.IsUsable ? AiDraftMessages.TurnedOff : Capability.Reason;

    /// <summary>Server warnings for the current suggestion, shown verbatim as plain text.</summary>
    public ObservableCollection<string> Warnings { get; } = [];

    /// <summary>Non-authoritative fact differences between the original and the editable text (FR-007).</summary>
    public ObservableCollection<FactHint> FactHints { get; } = [];

    [ObservableProperty]
    private AiDraftEditorState state;

    /// <summary>The editable text: starts as the original; becomes the suggestion when one arrives.</summary>
    [ObservableProperty]
    private string workingText = string.Empty;

    /// <summary>The assistant's last proposal, kept read-only for "Revert to proposal". Null for needs_clarification.</summary>
    [ObservableProperty]
    private string? proposalText;

    /// <summary>The user's explicit confirmation that identifiers, quantities, dates, negations and test results were checked.</summary>
    [ObservableProperty]
    private bool factsConfirmed;

    [ObservableProperty]
    private bool isSaving;

    /// <summary>AI-specific message (failure, cancellation, needs clarification). Never contains the user's text.</summary>
    [ObservableProperty]
    private string? aiMessage;

    /// <summary>Error from the record's normal save path on accept.</summary>
    [ObservableProperty]
    private string? saveErrorMessage;

    public bool IsRequesting => State == AiDraftEditorState.Requesting;

    public bool IsFinished => State is AiDraftEditorState.Accepted or AiDraftEditorState.Discarded;

    public bool HasProposal => ProposalText is not null;

    public bool HasManualText => _manualText is not null;

    public bool HasFactHints => FactHints.Count > 0;

    public bool HasWarnings => Warnings.Count > 0;

    public bool IsTextLocked => IsFinished || IsSaving;

    public bool CanConfirm => !IsFinished && !IsSaving;

    public string StatusText => State switch
    {
        AiDraftEditorState.Idle => "Your original text. Ask for a suggestion, or edit and save it yourself.",
        AiDraftEditorState.Requesting => "Requesting a suggestion. You can cancel; nothing is saved.",
        AiDraftEditorState.Suggested => "Suggestion ready for your review. Nothing has been saved.",
        AiDraftEditorState.NeedsClarification => "No suggestion: the assistant needs more detail.",
        AiDraftEditorState.Editing => "Editing. Nothing has been saved.",
        AiDraftEditorState.Accepted => "Accepted and saved through the record's normal save.",
        AiDraftEditorState.Discarded => "Discarded. Nothing was saved.",
        _ => "AI suggestion unavailable. Manual editing still works.",
    };

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is null || !Inputs.Contains(e.PropertyName))
        {
            return;
        }

        foreach (var name in new[]
        {
            nameof(IsRequesting), nameof(IsFinished), nameof(HasProposal), nameof(HasManualText), nameof(IsTextLocked),
            nameof(CanConfirm), nameof(CanGiveConsent), nameof(StatusText),
        })
        {
            OnPropertyChanged(name);
        }

        RequestSuggestionCommand.NotifyCanExecuteChanged();
        CancelRequestCommand.NotifyCanExecuteChanged();
        RevertToProposalCommand.NotifyCanExecuteChanged();
        RestoreManualTextCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
        AcceptCommand.NotifyCanExecuteChanged();
    }

    partial void OnWorkingTextChanged(string value)
    {
        // Any change to the text invalidates the confirmation: the user confirms the exact text that will be saved.
        FactsConfirmed = false;
        SaveErrorMessage = null;
        if (!_settingText && State is AiDraftEditorState.Idle or AiDraftEditorState.Suggested or AiDraftEditorState.NeedsClarification)
        {
            State = AiDraftEditorState.Editing;
        }

        RefreshFactHints();
    }

    private bool CanRequest() =>
        IsAiAvailable && !IsFinished && !IsRequesting && !IsSaving && !string.IsNullOrWhiteSpace(OriginalText) && (!NeedsConsent || ExternalConsent);

    /// <summary>Explicit user request. One at a time: while one is in flight a second invocation sends nothing.</summary>
    [RelayCommand(CanExecute = nameof(CanRequest), AllowConcurrentExecutions = true)]
    private async Task RequestSuggestionAsync()
    {
        if (!CanRequest())
        {
            return;
        }

        if (OriginalText.Length > AiDraftLimits.MaxSourceLength)
        {
            Fail(AiDraftMessages.TooLong);
            return;
        }

        var sessionGen = _session?.Generation;
        if (_session is not null && !_session.IsCurrentSession(sessionGen!.Value))
        {
            return;
        }

        var consent = NeedsConsent && ExternalConsent;
        ExternalConsent = false;
        var cts = _requestCts = new CancellationTokenSource();
        var seq = ++_requestSeq;
        AiMessage = null;
        NeedsRecordReload = false;
        SessionExpiredGeneration = null;
        SessionExpired = false;
        Warnings.Clear();
        ProcessingNotice = null;
        OnPropertyChanged(nameof(HasWarnings));
        State = AiDraftEditorState.Requesting;
        ApiResult<AiDraftResult> result;
        try
        {
            result = await _api.DraftAsync(new AiDraftRequest(Context.Task, Context.RecordId, OriginalText, Language, SourceVersion, consent), cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            if (seq == _requestSeq && (_session is null || _session.IsCurrentSession(sessionGen!.Value)))
            {
                Fail(AiDraftMessages.Cancelled);
            }

            return;
        }
        finally
        {
            if (ReferenceEquals(_requestCts, cts))
            {
                _requestCts = null;
            }
        }

        // Latest wins: a result for a cancelled, discarded or superseded request (or another session) is dropped.
        if (seq == _requestSeq && State == AiDraftEditorState.Requesting && (_session is null || _session.IsCurrentSession(sessionGen!.Value)))
        {
            Apply(result, sessionGen);
        }
    }

    [RelayCommand(CanExecute = nameof(IsRequesting))]
    private void CancelRequest()
    {
        if (!IsRequesting)
        {
            return;
        }

        StopRequest();
        Fail(AiDraftMessages.Cancelled);
    }

    private bool CanRevert() => HasProposal && !IsFinished && !IsRequesting && !IsSaving && WorkingText != ProposalText;

    [RelayCommand(CanExecute = nameof(CanRevert))]
    private void RevertToProposal()
    {
        if (!CanRevert())
        {
            return;
        }

        SetText(ProposalText!);
        _suggestionInUse = true;
        State = AiDraftEditorState.Suggested;
    }

    private bool CanRestoreManual() => HasManualText && !IsFinished && !IsRequesting && !IsSaving && WorkingText != _manualText;

    /// <summary>Brings back what the user had typed before the suggestion replaced the editable text.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreManual))]
    private void RestoreManualText()
    {
        if (!CanRestoreManual())
        {
            return;
        }

        SetText(_manualText!);
        _suggestionInUse = false;
        State = AiDraftEditorState.Editing;
    }

    private bool CanDiscard() => !IsFinished && !IsSaving;

    /// <summary>Saves nothing. An in-flight request is cancelled and its late result ignored.</summary>
    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void Discard()
    {
        if (!CanDiscard())
        {
            return;
        }

        StopRequest();
        State = AiDraftEditorState.Discarded;
        Finished?.Invoke(this, AiDraftOutcome.Discarded);
    }

    private bool CanAccept() => FactsConfirmed && !IsFinished && !IsRequesting && !IsSaving && !string.IsNullOrWhiteSpace(WorkingText);

    /// <summary>
    /// Saves the editable text through the record's normal authorized save, once. Guarded here as well as by CanExecute, so no
    /// key binding or direct invocation can bypass the confirmation. On a save error the text and confirmation are kept.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAccept), AllowConcurrentExecutions = true)]
    private async Task AcceptAsync()
    {
        if (!CanAccept())
        {
            return;
        }

        if (_session is not null && !_session.IsSignedIn)
        {
            SaveErrorMessage = AiDraftMessages.ForSave(new ApiError(ApiErrorKind.Unauthorized));
            return;
        }

        var sessionGen = _session?.Generation ?? 0;
        var saveCt = _saveScope.Token;
        IsSaving = true;
        SaveErrorMessage = null;
        try
        {
            var error = await _saveAccepted(WorkingText, BuildOrigin(), saveCt).ConfigureAwait(true);
            if (saveCt.IsCancellationRequested || (_session is not null && !_session.IsCurrentSession(sessionGen)))
            {
                if (error is { Kind: ApiErrorKind.Unauthorized } && _session is { IsExpired: true } && _session.Generation == sessionGen + 1)
                {
                    SaveErrorMessage = AiDraftMessages.ForSave(error);
                }

                return;
            }

            if (error is null)
            {
                State = AiDraftEditorState.Accepted;
                Finished?.Invoke(this, AiDraftOutcome.Accepted);
            }
            else
            {
                SaveErrorMessage = AiDraftMessages.ForSave(error);
            }
        }
        catch (OperationCanceledException)
        {
            if (!saveCt.IsCancellationRequested && (_session is null || _session.IsCurrentSession(sessionGen)))
            {
                SaveErrorMessage = "Save cancelled. Your text is kept.";
            }
        }
        finally
        {
            if (_session is null || _session.Generation == sessionGen)
            {
                IsSaving = false;
            }
        }
    }

    private void Apply(ApiResult<AiDraftResult> result, long? sessionGen)
    {
        if (!result.IsSuccess)
        {
            NeedsRecordReload = result.Error!.Kind == ApiErrorKind.StaleVersion;
            SessionExpiredGeneration = result.Error.Kind == ApiErrorKind.Unauthorized ? sessionGen : null;
            SessionExpired = result.Error.Kind == ApiErrorKind.Unauthorized;
            if (result.Error.Code == "ai_consent_required")
            {
                SetProcessing(new AiProcessing(Enabled: true, External: true, ConsentRequired: true));
            }

            Fail(AiDraftMessages.For(result.Error));
            return;
        }

        var draft = result.Value!;
        ProcessingNotice = AiDraftMessages.Processing(draft.External, draft.Qualification, draft.EditPolicy);
        foreach (var warning in draft.Warnings)
        {
            Warnings.Add(AiDraftMessages.Warning(AiDraftText.Sanitize(warning)));
        }

        OnPropertyChanged(nameof(HasWarnings));
        if (draft.Status == AiDraftStatus.NeedsClarification)
        {
            // No suggestion text is shown, even if the server sent some.
            ProposalText = null;
            AiMessage = AiDraftMessages.NeedsClarification;
            State = AiDraftEditorState.NeedsClarification;
            return;
        }

        var suggestion = AiDraftText.Sanitize(draft.Suggestion ?? string.Empty);
        if (string.IsNullOrWhiteSpace(suggestion))
        {
            Fail(AiDraftMessages.For(new ApiError(ApiErrorKind.Server, Code: "empty_suggestion")));
            return;
        }

        if (WorkingText != OriginalText && WorkingText != ProposalText)
        {
            _manualText = WorkingText;
        }

        ProposalText = suggestion;
        SetText(suggestion);
        RememberSuggestion(draft.SourceText);
        State = AiDraftEditorState.Suggested;
    }

    private void Fail(string message)
    {
        AiMessage = message;
        State = AiDraftEditorState.Failed;
    }

    private void SetText(string text)
    {
        _settingText = true;
        try
        {
            WorkingText = text;
        }
        finally
        {
            _settingText = false;
        }

        FactsConfirmed = false;
        OnPropertyChanged(nameof(HasManualText));
    }

    private void RefreshFactHints()
    {
        FactHints.Clear();
        if (WorkingText != OriginalText)
        {
            foreach (var hint in FactPreservation.Compare(OriginalText, WorkingText))
            {
                FactHints.Add(hint);
            }
        }

        OnPropertyChanged(nameof(HasFactHints));
    }
}
