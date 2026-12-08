using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>
/// Native sign-in. The password is passed straight to the command by the view (PasswordBox is not bindable), is never
/// stored in a property, and is cleared by the view after each attempt.
/// </summary>
public sealed partial class LoginViewModel : ObservableObject
{
    private readonly IAuthApi _auth;
    private readonly SessionState _session;

    public LoginViewModel(IAuthApi auth, SessionState session)
    {
        _auth = auth;
        _session = session;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionState.IsSigningOut))
            {
                OnPropertyChanged(nameof(CanSignIn));
            }
        };
    }

    [ObservableProperty]
    private string username = string.Empty;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSignIn))]
    private bool isBusy;

    /// <summary>False while a sign-in or sign-out is running; the view must not take the password then.</summary>
    public bool CanSignIn => !IsBusy && !_session.IsSigningOut;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SignInAsync(string? password, CancellationToken ct)
    {
        if (!CanSignIn)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrEmpty(password))
        {
            ErrorMessage = "Enter your username and password.";
            return;
        }

        IsBusy = true;
        var tokenIssued = false; // from here until SignIn, every way out must end the server session
        try
        {
            var login = await _auth.LoginAsync(Username.Trim(), password, ct).ConfigureAwait(true);
            if (!login.IsSuccess)
            {
                ErrorMessage = login.Error!.Kind == ApiErrorKind.Unauthorized
                    ? "Sign-in failed. Check your username and password."
                    : login.Error.UserMessage;
                return;
            }

            _session.SetPendingToken(login.Value!.AccessToken);
            tokenIssued = true;
            var me = await _auth.MeAsync(ct).ConfigureAwait(true);
            if (!me.IsSuccess)
            {
                await _auth.TryLogoutAsync().ConfigureAwait(true);
                _session.SignOut();
                ErrorMessage = me.Error!.UserMessage;
                return;
            }

            if (!me.Value!.IsTechnician && !me.Value.Roles.Contains("Supervisor"))
            {
                await _auth.TryLogoutAsync().ConfigureAwait(true);
                _session.SignOut();
                ErrorMessage = "This workbench is for technicians and supervisors.";
                return;
            }

            _session.SignIn(login.Value, me.Value);
            ErrorMessage = null;
        }
        catch (OperationCanceledException)
        {
            // Without a token nothing changed, and an "expired" notice with its kept input must stay.
            if (tokenIssued)
            {
                await _auth.TryLogoutAsync().ConfigureAwait(true);
                _session.SignOut();
            }

            ErrorMessage = "Sign-in cancelled.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
