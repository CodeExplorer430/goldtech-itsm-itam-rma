using System.ComponentModel;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>What the session ending, and a new sign-in, mean for the asset screen.</summary>
public sealed partial class AssetRepairViewModel
{
    private bool IsSessionActive => _session?.IsSignedIn ?? true;

    private bool IsCurrentSession(long sessionGen) => _session is null || _session.IsCurrentSession(sessionGen);

    private bool IsSameGeneration(long sessionGen) => _session is null || _session.Generation == sessionGen;

    private void ForgetExpiredSession()
    {
        if (ApiError.SaysSessionExpired(ErrorMessage))
        {
            ErrorMessage = null;
        }

        if (Change is { } form && ApiError.SaysSessionExpired(form.ErrorMessage))
        {
            form.ErrorMessage = null;
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SessionState.IsSignedIn))
        {
            return;
        }

        if (IsSessionActive)
        {
            ForgetExpiredSession();
        }
        else
        {
            _loadCts?.Cancel(); // nothing more is read behind the sign-in screen
            IsLoading = false;
            IsListLoading = false;
            Change?.ResetTransientActivity();
        }

        Change?.SubmitCommand.NotifyCanExecuteChanged();
    }
}
