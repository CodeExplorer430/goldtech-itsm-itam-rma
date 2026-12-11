using CommunityToolkit.Mvvm.ComponentModel;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// Native session. The opaque bearer token lives only in memory and is never persisted, logged or shown; closing the
/// app or signing out discards it. A 401 marks the session expired so the shell asks for sign-in again.
/// </summary>
public sealed partial class SessionState : ObservableObject
{
    private readonly object _gate = new();
    private long _generation;
    private string? _token;
    private CurrentUser? _user;

    [ObservableProperty]
    private DateTimeOffset? expiresAt;

    [ObservableProperty]
    private bool isExpired;

    /// <summary>Set while the server is asked to end the session: nothing may be sent or signed in until it answers.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn))]
    private bool isSigningOut;

    public CurrentUser? User
    {
        get => _user;
        private set => SetProperty(ref _user, value);
    }

    /// <summary>False whenever the sign-in screen covers the workbench; view models refuse commands then.</summary>
    public bool IsSignedIn => User is not null && !IsExpired && !IsSigningOut;

    /// <summary>Monotonically incremented on every session boundary so delayed async replies cannot cross sessions.</summary>
    public long Generation => Volatile.Read(ref _generation);

    /// <summary>Read by the HTTP bearer handler only.</summary>
    public string? AccessToken => _token;

    /// <summary>True only when a session is active and still on the captured generation.</summary>
    public bool IsCurrentSession(long generation) => IsSignedIn && Generation == generation;

    public void SignIn(LoginResult login, CurrentUser currentUser)
    {
        lock (_gate)
        {
            _token = login.AccessToken;
            Interlocked.Increment(ref _generation);
        }

        ExpiresAt = login.ExpiresAt;
        IsExpired = false;
        User = currentUser;
        OnPropertyChanged(nameof(IsSignedIn));
    }

    public void SetPendingToken(string token)
    {
        lock (_gate)
        {
            _token = token;
            Interlocked.Increment(ref _generation);
        }
    }

    public void ReportExpired()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _generation);
        }

        IsExpired = true;
        OnPropertyChanged(nameof(IsSignedIn));
    }

    /// <summary>Atomically expires the session only when <paramref name="generation"/> is still the current active session.</summary>
    public bool ReportExpiredIfCurrent(long generation)
    {
        long expiredGeneration;
        lock (_gate)
        {
            if (!IsCurrentSession(generation))
            {
                return false;
            }

            expiredGeneration = Interlocked.Increment(ref _generation);
        }

        if (Generation == expiredGeneration)
        {
            IsExpired = true;
            OnPropertyChanged(nameof(IsSignedIn));
        }

        return true;
    }

    public void SignOut()
    {
        lock (_gate)
        {
            _token = null;
            Interlocked.Increment(ref _generation);
        }

        ExpiresAt = null;
        IsExpired = false;
        User = null;
        OnPropertyChanged(nameof(IsSignedIn));
    }
}
