using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Goldtech.Desktop;

/// <summary>
/// Chooses the light, dark or high-contrast token set. High contrast follows the Windows setting
/// (<see cref="SystemParameters.HighContrast"/>) and wins over light/dark, which follows the Windows app theme. Re-applied when
/// the user changes either, because system colours are copied into the brushes when a dictionary loads.
/// Meaning never depends on colour alone.
/// </summary>
public sealed class ThemeService(Application app)
{
    private ApplicationTheme _current = ApplicationTheme.Light;

    public bool IsHighContrast => _current == ApplicationTheme.HighContrast;

    /// <summary>Applies the current system settings and keeps following them for the life of the application.</summary>
    public void Attach()
    {
        ApplyAccent();
        Apply(SystemParameters.HighContrast);
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
            {
                app.Dispatcher.InvokeAsync(() => Apply(SystemParameters.HighContrast));
            }
        };
        SystemEvents.UserPreferenceChanged += (_, _) => app.Dispatcher.InvokeAsync(() => Apply(SystemParameters.HighContrast));
    }

    public void Apply(bool highContrast) =>
        Apply(highContrast ? ApplicationTheme.HighContrast : SystemUsesDarkApps() ? ApplicationTheme.Dark : ApplicationTheme.Light);

    /// <summary>Swaps the token dictionary and the WPF-UI theme. Safe to call repeatedly (also used by the smoke harness).</summary>
    public void Apply(ApplicationTheme theme)
    {
        if (theme == _current && theme != ApplicationTheme.HighContrast)
        {
            return; // Light is what App.xaml already loaded: leave the proven startup path untouched.
        }

        var file = theme switch
        {
            ApplicationTheme.HighContrast => "Tokens.HighContrast.xaml",
            ApplicationTheme.Dark => "Tokens.Dark.xaml",
            _ => "Tokens.xaml",
        };
        var merged = app.Resources.MergedDictionaries;
        var index = merged.ToList().FindIndex(d => d.Source?.OriginalString.Contains("Themes/Tokens", StringComparison.OrdinalIgnoreCase) == true);
        var tokens = new ResourceDictionary { Source = new Uri($"pack://application:,,,/Goldtech.Desktop;component/Themes/{file}", UriKind.Absolute) };
        if (index >= 0)
        {
            merged[index] = tokens;
        }
        else
        {
            merged.Add(tokens);
        }

        _current = theme;
        ApplicationThemeManager.Apply(theme, WindowBackdropType.None, updateAccent: false);
        ApplyAccent();
    }

    // Fluent accent = Goldtech blue instead of the user's Windows accent; in high contrast, the system highlight.
    private void ApplyAccent()
    {
        if (app.TryFindResource("Color.Primary") is not Color primary)
        {
            return;
        }

        if (IsHighContrast)
        {
            // WPF-UI writes accent brushes into Application.Resources and never removes them, so the brand ones must be overwritten.
            // All four shades are given so none is derived (lightened or darkened) from the highlight colour.
            ApplicationAccentColorManager.Apply(primary, primary, primary, primary);
        }
        else
        {
            ApplicationAccentColorManager.Apply(primary, _current);
        }

        PaintPrimaryButtons();
    }

    // A reloaded WPF-UI theme dictionary paints the primary button with the Windows accent, and its high-contrast palettes
    // hard-code one contrast theme. So set the button colours after every accent change.
    private void PaintPrimaryButtons()
    {
        foreach (var (state, fill) in new[] { ("", "Default"), ("PointerOver", "Secondary"), ("Pressed", "Tertiary") })
        {
            app.Resources["AccentButtonBackground" + state] = IsHighContrast ? SystemColors.HighlightBrush : app.FindResource($"AccentFillColor{fill}Brush");
            app.Resources["AccentButtonForeground" + state] = IsHighContrast ? SystemColors.HighlightTextBrush : app.FindResource("TextOnAccentFillColorPrimaryBrush");
        }
    }

    private static bool SystemUsesDarkApps() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
}
