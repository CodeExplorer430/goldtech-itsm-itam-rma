using CommunityToolkit.Mvvm.ComponentModel;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Native session. The opaque bearer token lives only in memory and is never persisted, logged or shown; closing the
/// app or signing out discards it. A 401 marks the session expired so the shell asks for sign-in again.
/// </summary>
public sealed partial class SessionState : ObservableObject
{
    private string? _token;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn))]
    private CurrentUser? user;

    [ObservableProperty]
    private DateTimeOffset? expiresAt;

    [ObservableProperty]
    private bool isExpired;

    /// <summary>Set while the server is asked to end the session: nothing may be sent or signed in until it answers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn))]
    private bool isSigningOut;

    /// <summary>False whenever the sign-in screen covers the workbench; view models refuse commands then.</summary>
    public bool IsSignedIn => User is not null && !IsExpired && !IsSigningOut;

    /// <summary>Read by the HTTP bearer handler only.</summary>
    public string? AccessToken => _token;

    public void SignIn(LoginResult login, CurrentUser currentUser)
    {
        _token = login.AccessToken;
        ExpiresAt = login.ExpiresAt;
        User = currentUser;
        IsExpired = false;
        OnPropertyChanged(nameof(IsSignedIn));
    }

    public void SetPendingToken(string token) => _token = token;

    public void ReportExpired()
    {
        IsExpired = true;
        OnPropertyChanged(nameof(IsSignedIn));
    }

    public void SignOut()
    {
        _token = null;
        ExpiresAt = null;
        User = null;
        IsExpired = false;
        OnPropertyChanged(nameof(IsSignedIn));
    }
}
