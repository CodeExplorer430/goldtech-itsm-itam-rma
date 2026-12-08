using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>
/// Runtime quality checks over the rendered pages (the layout walk is in SmokeRunner.Layout.cs): accessible names (computed
/// from the real automation peers), label-in-name, live regions and the high-contrast token swap. They are automated checks of
/// the visual tree. They do not replace a screen-reader session or a Windows contrast-theme walkthrough.
/// </summary>
internal sealed partial class SmokeRunner
{
    private static bool IsInside(DependencyObject node, DependencyObject root)
    {
        for (DependencyObject? current = node; current is not null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, root))
            {
                return true;
            }
        }

        return false;
    }

    private IEnumerable<string> NameProblems(string page)
    {
        foreach (var c in Descendants<Control>(_window).Where(c => c.IsVisible && c.TemplatedParent is null or ContentPresenter && c is (ButtonBase and not DataGridColumnHeader) or TextBoxBase or ComboBox or DataGrid or PasswordBox or CheckBox))
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(c);
            var name = peer?.GetName() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = peer?.GetLabeledBy()?.GetName() ?? string.Empty; // a Label with Target is exposed to UI Automation as LabeledBy
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                yield return $"{page}: {c.GetType().Name} '{c.Name}' (data context {(c as FrameworkElement)?.DataContext?.GetType().Name ?? "none"}) has no accessible name";
                continue;
            }

            if (c is ButtonBase { Content: string visible } && !Normalize(name).Contains(Normalize(visible), StringComparison.Ordinal) && Normalize(visible).Length > 0)
            {
                yield return $"{page}: button '{visible}' accessible name is '{name}'";
            }
        }
    }

    private async Task CheckLiveRegionsAsync()
    {
        var block = Descendants<TextBlock>(_window).FirstOrDefault(t => t.IsVisible && AutomationProperties.GetLiveSetting(t) != AutomationLiveSetting.Off);
        if (block is null)
        {
            Check("Q3.live-region", "A live-region text block is present on the queue page", false, "none found");
            return;
        }

        var before = LiveRegions.Announcements;
        block.SetCurrentValue(TextBlock.TextProperty, "Smoke probe: live region");
        await FlushAsync();
        Check("Q3.live-region", "A text change in a live region raises a LiveRegionChanged event", LiveRegions.Announcements > before,
            $"announcements {before} -> {LiveRegions.Announcements}, setting={AutomationProperties.GetLiveSetting(block)}");
        block.ClearValue(TextBlock.TextProperty);
    }

    private async Task CheckHighContrastAsync()
    {
        if (app is not Goldtech.Desktop.App desktop)
        {
            Check("Q4.high-contrast", "Application is the desktop App", false, app.GetType().Name);
            return;
        }

        try
        {
            desktop.Theme.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light); // the baseline must be the theme restored to below
            await FlushAsync();
            var before = string.Join(" ", AccentColours().Select(a => $"{a.Key}={a.Colour}"));
            desktop.Theme.Apply(true);
            await FlushAsync();
            var surface = (app.TryFindResource("Brush.Surface") as SolidColorBrush)?.Color;
            var primary = (app.TryFindResource("Brush.Primary") as SolidColorBrush)?.Color;
            var swapped = surface == SystemColors.WindowColor && primary == SystemColors.HighlightColor && desktop.Theme.IsHighContrast;
            var offAccent = AccentColours().Where(a => a.Colour != SystemColors.HighlightColor).Select(a => $"{a.Key}={a.Colour}").ToList();
            Capture("05-highcontrast");
            desktop.Theme.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light); // Apply(false) would follow a dark-mode Windows
            await FlushAsync();
            var restored = (app.TryFindResource("Brush.Surface") as SolidColorBrush)?.Color == Colors.White && !desktop.Theme.IsHighContrast
                && string.Join(" ", AccentColours().Select(a => $"{a.Key}={a.Colour}")) == before;
            var left = string.Join(" ", AccentColours().Select(a => $"{a.Key}={a.Colour}"));
            Check("Q4.accent", "In high contrast every accent resource is the system highlight, not the Goldtech colour", offAccent.Count == 0,
                offAccent.Count == 0 ? $"highlight={SystemColors.HighlightColor}" : $"highlight={SystemColors.HighlightColor}; " + string.Join("; ", offAccent));
            Check("Q4.high-contrast", "High-contrast tokens replace the light tokens (system colours) and the light set returns", swapped && restored,
                $"swapped={swapped} restored={restored} surface={surface} primary={primary} before: {before} after: {left}");
        }
        catch (Exception ex)
        {
            Check("Q4.high-contrast", "High-contrast token swap", false, ex.GetType().Name + ": " + ex.Message);
        }
    }

    // AccentButtonBackground is what the primary button is painted with; the others are what ThemeService overrides.
    private IEnumerable<(string Key, Color? Colour)> AccentColours() =>
        new[] { "SystemAccentColor", "SystemAccentColorPrimary", "SystemAccentColorSecondary", "SystemAccentColorTertiary", "SystemAccentBrush", "AccentFillColorDefaultBrush", "AccentButtonBackground" }
            .Select(key => (key, app.TryFindResource(key) switch { Color c => c, SolidColorBrush b => b.Color, _ => (Color?)null }));

    private async Task CheckDarkThemeAsync()
    {
        var desktop = (Goldtech.Desktop.App)app;
        desktop.Theme.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark);
        await FlushAsync();
        var surface = (app.TryFindResource("Brush.Surface") as SolidColorBrush)?.Color;
        Capture("09-dark-queue");
        Execute(Binding(Key.F2, ModifierKeys.None));
        await FlushAsync();
        Capture("09-dark-workspace");
        Execute(Binding(Key.Q, ModifierKeys.Alt));
        desktop.Theme.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light);
        await FlushAsync();
        var restored = (app.TryFindResource("Brush.Surface") as SolidColorBrush)?.Color == Colors.White;
        Check("Q6.dark", "Dark tokens replace the light tokens and the light set returns", surface == Color.FromRgb(0x25, 0x25, 0x26) && restored,
            $"surface={surface} restored={restored}");
    }

    private static T? Ancestor<T>(DependencyObject child)
        where T : DependencyObject
    {
        for (var parent = VisualTreeHelper.GetParent(child); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is T match)
            {
                return match;
            }
        }

        return default;
    }

    private static string Normalize(string text) =>
        Regex.Replace(Regex.Replace(text, @"\s*\([^)]*\)", " ").Replace("...", " ").Replace("…", " "), @"\s+", " ").Trim().ToLowerInvariant();
}
