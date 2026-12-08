using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Goldtech.Desktop.Views;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>
/// Tab order walked with <see cref="UIElement.MoveFocus"/>, which uses the same keyboard navigation as Tab. It does not send Tab
/// keys, so a control's own Tab key handling (DataGrid cell editing) and the visible focus rectangle are not covered.
/// </summary>
internal sealed partial class SmokeRunner
{
    private UIElement? Focused() => (Keyboard.FocusedElement ?? FocusManager.GetFocusedElement(_window)) as UIElement;

    /// <summary>Focus stops from the current element until one repeats. Closed means the cycle returned to its first stop.</summary>
    private (List<UIElement> Stops, bool Closed) TabCycle(FocusNavigationDirection direction)
    {
        var stops = new List<UIElement>();
        var current = Focused();
        while (current is not null && stops.Count < 500 && current.MoveFocus(new TraversalRequest(direction)))
        {
            current = Focused();
            if (current is null || stops.Contains(current))
            {
                return (stops, current is not null && ReferenceEquals(current, stops[0]));
            }

            stops.Add(current);
        }

        return (stops, false);
    }

    private static string Describe(UIElement e) => $"{e.GetType().Name} '{AutomationProperties.GetName(e)}'";

    private async Task CheckLoginFocusTrapAsync(LoginView login)
    {
        await FlushAsync();
        var problems = new List<string>();
        var counts = new List<string>();
        foreach (var direction in new[] { FocusNavigationDirection.Next, FocusNavigationDirection.Previous })
        {
            var (stops, closed) = TabCycle(direction);
            counts.Add($"{direction}={stops.Count}");
            problems.AddRange(stops.Where(s => !IsInside(s, login)).Select(s => $"{direction} left the overlay to {Describe(s)}"));
            if (!closed || stops.Count < 3)
            {
                problems.Add($"{direction}: closed={closed} stops={stops.Count}");
            }
        }

        Check("Q9.tab.login", "While the login overlay shows, Tab and Shift+Tab stay inside it", problems.Count == 0,
            problems.Count == 0 ? string.Join(" ", counts) : string.Join("; ", problems.Distinct().Take(6)));
    }

    private async Task CheckTabTraversalAsync()
    {
        foreach (var (page, open, _) in Pages().ToList())
        {
            open();
            await SettleAsync();
            var (stops, closed) = TabCycle(FocusNavigationDirection.Next);
            var unreached = AppControls().Where(c => c is { IsEnabled: true, Focusable: true, IsTabStop: true } && !stops.Any(s => IsInside(s, c)))
                .Select(Describe).ToList();
            var hidden = stops.Where(s => !s.IsVisible).Select(Describe).ToList();
            Check($"Q9.tab.{page}", "Tab cycles through the page and reaches every enabled control, never a hidden one",
                closed && unreached.Count == 0 && hidden.Count == 0,
                $"stops={stops.Count} closed={closed}"
                + (unreached.Count > 0 ? " unreached: " + string.Join(", ", unreached.Take(6)) : string.Empty)
                + (hidden.Count > 0 ? " hidden: " + string.Join(", ", hidden.Take(6)) : string.Empty));
        }

        Execute(Binding(Key.Q, ModifierKeys.Alt));
        await SettleAsync();
    }
}
