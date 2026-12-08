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
    }

    [ObservableProperty]
    private string username = string.Empty;

    [ObservableProperty]
    private string? errorMessage;

    [ObservableProperty]
    private bool isBusy;

    [RelayCommand]
    private async Task SignInAsync(string? password, CancellationToken ct)
    {
        if (IsBusy || _session.IsSigningOut)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrEmpty(password))
        {
            ErrorMessage = "Enter your username and password.";
            return;
        }

        IsBusy = true;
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
            var me = await _auth.MeAsync(ct).ConfigureAwait(true);
            if (!me.IsSuccess)
            {
                _session.SignOut();
                ErrorMessage = me.Error!.UserMessage;
                return;
            }

            if (!me.Value!.IsTechnician && !me.Value.Roles.Contains("Supervisor"))
            {
                await _auth.LogoutAsync(ct).ConfigureAwait(true);
                _session.SignOut();
                ErrorMessage = "This workbench is for technicians and supervisors.";
                return;
            }

            _session.SignIn(login.Value, me.Value);
            ErrorMessage = null;
        }
        catch (OperationCanceledException)
        {
            _session.SignOut();
            ErrorMessage = "Sign-in cancelled.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
