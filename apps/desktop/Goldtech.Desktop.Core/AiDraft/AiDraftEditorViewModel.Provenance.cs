using CommunityToolkit.Mvvm.ComponentModel;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

// Request parameters and draft provenance of the AI documentation editor (SPEC-005). The origin recorded with an accepted draft
// is the server's echo of the original note, never a client reconstruction, and exists only for text that came from a suggestion.
public sealed partial class AiDraftEditorViewModel
{
    private string? _echoedSource;
    private bool _suggestionInUse;

    /// <summary>Languages offered for the next request (contract values <c>en</c>, <c>fil</c>, <c>taglish</c>).</summary>
    public IReadOnlyList<AiDraftLanguage> Languages => AiDraftLanguages.All;

    /// <summary>Contract language code sent with the next request. Unknown values fall back to the default.</summary>
    [ObservableProperty]
    private string language = AiDraftLanguages.Default;

    /// <summary>The record version the next request carries. The host keeps it current with <see cref="UpdateSourceVersion"/>.</summary>
    public long? SourceVersion { get; private set; }

    /// <summary>
    /// True after the server reported the record changed since the version this editor sent (412 <c>stale_source_version</c>).
    /// The editor never retries by itself: the host reloads the record, pushes the new version, and the user asks again.
    /// </summary>
    [ObservableProperty]
    private bool needsRecordReload;

    /// <summary>True when the server answered 401: the host reports the session as expired (nothing is retried).</summary>
    [ObservableProperty]
    private bool sessionExpired;

    /// <summary>Session generation captured when the 401-producing request started, so stale replies never expire a newer session.</summary>
    public long? SessionExpiredGeneration { get; private set; }

    /// <summary>Whether the last answer was produced locally or externally; null when the server did not say.</summary>
    [ObservableProperty]
    private string? processingNotice;

    partial void OnLanguageChanged(string value)
    {
        if (!AiDraftLanguages.IsKnown(value))
        {
            Language = AiDraftLanguages.Default;
        }
    }

    /// <summary>Called by the host whenever it has (re)read the record. A request always carries the latest version pushed here.</summary>
    public void UpdateSourceVersion(long? version)
    {
        if (version == SourceVersion)
        {
            return;
        }

        SourceVersion = version;
        if (NeedsRecordReload)
        {
            NeedsRecordReload = false;
            if (State == AiDraftEditorState.Failed)
            {
                AiMessage = AiDraftMessages.TicketReloaded;
            }
        }
    }

    private void RememberSuggestion(string? echoedSource)
    {
        _echoedSource = echoedSource;
        _suggestionInUse = true;
    }

    /// <summary>
    /// The origin to save with the text: present only when the text derives from a server suggestion (not the user's restored own
    /// wording) and the server echoed the original. <c>ReviewAccepted</c> mirrors the technician's facts-confirmed box.
    /// </summary>
    private DraftOrigin? BuildOrigin() =>
        _suggestionInUse && _echoedSource is not null ? new DraftOrigin(_echoedSource, FactsConfirmed) : null;

    /// <summary>The user signed in again: drop the messages that only asked for that. The text and any proposal stay.</summary>
    public void ForgetExpiredSession()
    {
        if (SessionExpired)
        {
            SessionExpiredGeneration = null;
            SessionExpired = false;
            AiMessage = null;
        }

        if (ApiError.SaysSessionExpired(SaveErrorMessage))
        {
            SaveErrorMessage = null;
        }
    }

    /// <summary>Cancels any in-flight AI request or save on session end so same-user relogin never resumes stuck.</summary>
    public void CancelTransientWork()
    {
        StopRequest();
        _saveScope.Cancel();
        _saveScope = new CancellationTokenSource();
        IsSaving = false;
        if (State == AiDraftEditorState.Requesting)
        {
            State = HasProposal || WorkingText != OriginalText ? AiDraftEditorState.Editing : AiDraftEditorState.Idle;
        }
    }

    /// <summary>The host closed the editor without a user decision (another ticket, sign-out): stop any request and drop its result.</summary>
    public void Abandon() => CancelTransientWork();

    private void StopRequest()
    {
        _requestSeq++;
        _requestCts?.Cancel();
        _requestCts = null;
    }
}
