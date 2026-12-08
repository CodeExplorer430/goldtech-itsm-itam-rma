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
/// Runtime quality checks over the rendered pages: layout at the minimum supported window width, accessible names (computed
/// from the real automation peers), label-in-name, live regions and the high-contrast token swap. They are automated checks of
/// the visual tree. They do not replace a screen-reader session or a Windows contrast-theme walkthrough.
/// </summary>
internal sealed partial class SmokeRunner
{
    private async Task CheckPageQualityAsync()
    {
        var shell = _window.Shell;
        var layoutProblems = new List<string>();
        var nameProblems = new List<string>();
        var pages = new List<string>();
        var focusProblems = new List<string>();

        async Task VisitAsync(string page, Action open, Func<DependencyObject?>? host = null)
        {
            open();
            await FlushAsync();
            await WaitUntilAsync(() => !shell.Detail.IsBusy);
            await FlushAsync();
            await FlushAsync();
            if (host?.Invoke() is { } root && FocusManager.GetFocusedElement(_window) is DependencyObject focused && !IsInside(focused, root))
            {
                focusProblems.Add($"{page}: focus stayed on {focused.GetType().Name} outside the new page");
            }
            else if (host is not null && FocusManager.GetFocusedElement(_window) is null)
            {
                focusProblems.Add($"{page}: nothing has focus after the switch");
            }

            pages.Add(page);
            layoutProblems.AddRange(LayoutProblems(page));
            nameProblems.AddRange(NameProblems(page));
        }

        var widths = new List<string>();
        var railProblems = new List<string>();
        foreach (var (width, height) in new[] { (1000.0, 600.0), (1280.0, 720.0), (1920.0, 1000.0) })
        {
            _window.Width = width;
            _window.Height = height;
            _window.UpdateLayout();
            await FlushAsync();
            var at = $"@{_window.ActualWidth:0}";
            widths.Add($"{_window.ActualWidth:0}x{_window.ActualHeight:0}{(_window.IsCompact ? " compact" : string.Empty)}");
            if (_window.IsCompact != _window.ActualWidth < Goldtech.Desktop.MainWindow.CompactBelowWidth)
            {
                railProblems.Add($"{at}: compact={_window.IsCompact}");
            }

            await VisitAsync($"queue {at}", () => Execute(Binding(Key.Q, ModifierKeys.Alt)));
            await VisitAsync($"workspace {at}", () => Execute(Binding(Key.F2, ModifierKeys.None)), () => Descendants<Goldtech.Desktop.Views.WorkspacePage>(_window).FirstOrDefault());
            Capture($"06-workspace-{width:0}");
            foreach (var module in shell.Modules.Where(m => m.Capability.State != CapabilityState.Unavailable))
            {
                await VisitAsync($"module {module.Kind} {at}", () => shell.OpenModuleCommand.Execute(module),
                    () => Descendants<ContentControl>(_window).FirstOrDefault(c => ReferenceEquals(c.Content, module.Content)));
                Capture($"07-module-{module.Kind}-{width:0}");
            }

            Execute(Binding(Key.Q, ModifierKeys.Alt));
            await FlushAsync();
            Capture($"08-queue-{width:0}");
        }

        Check("Q1.layout", $"No control is clipped or squeezed ({string.Join(", ", widths)})", layoutProblems.Count == 0 && railProblems.Count == 0,
            layoutProblems.Count + railProblems.Count == 0 ? $"{pages.Count} page renders" : string.Join("; ", railProblems.Concat(layoutProblems).Take(8)));
        Check("Q2.names", "Every interactive control exposes an accessible name and visible button text is contained in it (WCAG 2.5.3)", nameProblems.Count == 0,
            nameProblems.Count == 0 ? $"{pages.Count} pages" : string.Join("; ", nameProblems.Distinct().Take(12)));
        Check("Q5.focus", "Switching to the workspace or a module moves focus into the new page", focusProblems.Count == 0,
            focusProblems.Count == 0 ? $"{pages.Count - 1} switches" : string.Join("; ", focusProblems));
        await CheckLiveRegionsAsync();
    }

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

    private IEnumerable<string> LayoutProblems(string page)
    {
        foreach (var c in Descendants<Control>(_window).Where(c => c.IsVisible && c.ActualWidth > 0 && c.TemplatedParent is null && (c is TextBoxBase or ButtonBase or ComboBox or DataGrid or PasswordBox)))
        {
            var label = $"{page}: {c.GetType().Name} '{AutomationProperties.GetName(c)}'";
            if (c is TextBoxBase && c.ActualWidth < 120)
            {
                yield return $"{label} only {c.ActualWidth:0} px wide";
            }

            if (c is ButtonBase and not DataGridColumnHeader && c.ActualWidth < 40)
            {
                yield return $"{label} only {c.ActualWidth:0} px wide";
            }

            var scroller = Ancestor<ScrollViewer>(c);
            var limit = scroller is { HorizontalScrollBarVisibility: ScrollBarVisibility.Disabled } ? scroller.ViewportWidth : scroller is null ? _window.ActualWidth : double.PositiveInfinity;
            if (double.IsInfinity(limit))
            {
                continue;
            }

            var reference = (FrameworkElement)(scroller ?? (DependencyObject)_window);
            var bounds = c.TransformToAncestor(reference).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
            if (bounds.Right > limit + 1.5)
            {
                yield return $"{label} extends {bounds.Right - limit:0} px past the visible width";
            }
        }
    }

    private IEnumerable<string> NameProblems(string page)
    {
        foreach (var c in Descendants<Control>(_window).Where(c => c.IsVisible && c.TemplatedParent is null && c is (ButtonBase and not DataGridColumnHeader) or TextBoxBase or ComboBox or DataGrid or PasswordBox or CheckBox))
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
            desktop.Theme.Apply(true);
            await FlushAsync();
            var surface = (app.TryFindResource("Brush.Surface") as SolidColorBrush)?.Color;
            var primary = (app.TryFindResource("Brush.Primary") as SolidColorBrush)?.Color;
            var swapped = surface == SystemColors.WindowColor && primary == SystemColors.HighlightColor && desktop.Theme.IsHighContrast;
            Capture("05-highcontrast");
            desktop.Theme.Apply(false);
            await FlushAsync();
            var restored = (app.TryFindResource("Brush.Surface") as SolidColorBrush)?.Color == Colors.White && !desktop.Theme.IsHighContrast;
            Check("Q4.high-contrast", "High-contrast tokens replace the light tokens (system colours) and the light set returns", swapped && restored,
                $"swapped={swapped} restored={restored} surface={surface} primary={primary}");
        }
        catch (Exception ex)
        {
            Check("Q4.high-contrast", "High-contrast token swap", false, ex.GetType().Name + ": " + ex.Message);
        }
    }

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
