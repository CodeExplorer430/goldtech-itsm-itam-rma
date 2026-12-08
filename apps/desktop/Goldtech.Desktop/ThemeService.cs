using System.Windows;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Goldtech.Desktop;

/// <summary>
/// Chooses between the light design tokens and the high-contrast token set. High contrast follows the Windows setting
/// (<see cref="SystemParameters.HighContrast"/>) and is re-applied when the user switches contrast theme, because the
/// system colours are copied into the brushes when the dictionary loads. Meaning never depends on colour alone.
/// </summary>
public sealed class ThemeService(Application app)
{
    private const string LightTokens = "pack://application:,,,/Goldtech.Desktop;component/Themes/Tokens.xaml";
    private const string HighContrastTokens = "pack://application:,,,/Goldtech.Desktop;component/Themes/Tokens.HighContrast.xaml";

    public bool IsHighContrast { get; private set; }

    /// <summary>Applies the current system setting and keeps following it for the life of the application.</summary>
    public void Attach()
    {
        Apply(SystemParameters.HighContrast);
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
            {
                app.Dispatcher.InvokeAsync(() => Apply(SystemParameters.HighContrast));
            }
        };
        SystemEvents.UserPreferenceChanged += (_, _) =>
        {
            if (SystemParameters.HighContrast)
            {
                app.Dispatcher.InvokeAsync(() => Apply(true));
            }
        };
    }

    /// <summary>Swaps the token dictionary and the WPF-UI theme. Safe to call repeatedly (also used by the smoke harness).</summary>
    public void Apply(bool highContrast)
    {
        if (!highContrast && !IsHighContrast)
        {
            return; // Light is what App.xaml already loaded: leave the proven startup path untouched.
        }

        var merged = app.Resources.MergedDictionaries;
        var index = merged.ToList().FindIndex(d => d.Source?.OriginalString.Contains("Themes/Tokens", StringComparison.OrdinalIgnoreCase) == true
                                                   && d.Source.OriginalString.Contains("Styles", StringComparison.OrdinalIgnoreCase) == false);
        var tokens = new ResourceDictionary { Source = new Uri(highContrast ? HighContrastTokens : LightTokens, UriKind.Absolute) };
        if (index >= 0)
        {
            merged[index] = tokens;
        }
        else
        {
            merged.Add(tokens);
        }

        ApplicationThemeManager.Apply(highContrast ? ApplicationTheme.HighContrast : ApplicationTheme.Light, WindowBackdropType.None, updateAccent: false);
        IsHighContrast = highContrast;
    }
}
