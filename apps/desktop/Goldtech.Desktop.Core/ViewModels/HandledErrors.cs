using CommunityToolkit.Mvvm.ComponentModel;

namespace Goldtech.Desktop.Core.ViewModels;

/// <summary>
/// Counts the unexpected errors the app survived. From the third on, the window may no longer be trustworthy, so the user is
/// told to restart; nothing withdraws that or ends the app. It keeps a number only: never a message or anything typed.
/// </summary>
public sealed partial class HandledErrors : ObservableObject
{
    public const string Advice =
        "Several errors have occurred, so this window may no longer be reliable. Copy any unsaved text somewhere safe, then close and restart the app.";

    private int _count;

    /// <summary>Null until the third error.</summary>
    public string? RestartAdvice => _count < 3 ? null : Advice;

    public void Record()
    {
        if (_count < 3 && ++_count == 3)
        {
            OnPropertyChanged(nameof(RestartAdvice));
        }
    }
}
