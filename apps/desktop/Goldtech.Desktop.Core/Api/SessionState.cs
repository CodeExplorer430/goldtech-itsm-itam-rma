using CommunityToolkit.Mvvm.ComponentModel;

namespace Goldtech.Desktop.Core.Api;

/// <summary>Tracks whether the user's session expired (401). Tokens are never held here.</summary>
public sealed partial class SessionState : ObservableObject
{
    [ObservableProperty]
    private bool isExpired;

    public void ReportExpired() => IsExpired = true;

    public void Reset() => IsExpired = false;
}
