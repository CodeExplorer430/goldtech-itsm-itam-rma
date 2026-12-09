using CommunityToolkit.Mvvm.ComponentModel;

namespace Goldtech.Desktop.Core.AiDraft;

// Where the text would go (SPEC-005 FR-014..016). Unknown is treated as external. Consent covers one request: the box starts
// unticked and is cleared when a request is sent. The server enforces consent too; this only keeps the user informed.
public sealed partial class AiDraftEditorViewModel
{
    private AiProcessing? _processing;

    [ObservableProperty]
    private bool externalConsent;

    /// <summary>Completes when the capability call has been answered (or failed).</summary>
    public Task ProcessingCheck { get; private set; } = Task.CompletedTask;

    public bool NeedsConsent => IsAiAvailable && _processing is not { StaysLocal: true };

    /// <summary>A tick made while a request runs would silently carry over to the next one.</summary>
    public bool CanGiveConsent => CanConfirm && !IsRequesting;

    /// <summary>Shown before anything is sent; null when no request can be made at all.</summary>
    public string? DestinationNotice => !IsAiAvailable ? null
        : IsDemo ? AiDraftMessages.DestinationDemo
        : _processing switch
        {
            null => AiDraftMessages.DestinationUnknown,
            { StaysLocal: true } => AiDraftMessages.DestinationLocal,
            _ => AiDraftMessages.DestinationExternal,
        };

    private async Task CheckProcessingAsync()
    {
        var result = await _api.GetCapabilityAsync(CancellationToken.None).ConfigureAwait(true);
        if (result.IsSuccess)
        {
            SetProcessing(result.Value!);
        }
    }

    private void SetProcessing(AiProcessing processing)
    {
        _processing = processing;
        foreach (var name in new[] { nameof(IsAiAvailable), nameof(UnavailableReason), nameof(NeedsConsent), nameof(DestinationNotice) })
        {
            OnPropertyChanged(name);
        }

        RequestSuggestionCommand.NotifyCanExecuteChanged();
    }
}
