using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Goldtech.Desktop;

/// <summary>
/// WPF does not announce a text change just because <c>AutomationProperties.LiveSetting</c> is set: the element's automation peer has to
/// raise <c>LiveRegionChanged</c>. Setting <see cref="AnnounceProperty"/> on a TextBlock (done by the ErrorText and LiveStatus styles) makes it
/// announce non-empty text changes to screen readers. It never reads, stores or transforms the text.
/// </summary>
public static class LiveRegions
{
    public static readonly DependencyProperty AnnounceProperty =
        DependencyProperty.RegisterAttached("Announce", typeof(bool), typeof(LiveRegions), new PropertyMetadata(false, OnAnnounceChanged));

    private static readonly DependencyPropertyDescriptor TextChanged = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));

    /// <summary>Number of LiveRegionChanged events raised since startup (diagnostic; the smoke harness asserts it moves).</summary>
    public static int Announcements { get; private set; }

    public static bool GetAnnounce(DependencyObject element) => (bool)element.GetValue(AnnounceProperty);

    public static void SetAnnounce(DependencyObject element, bool value) => element.SetValue(AnnounceProperty, value);

    private static void OnAnnounceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block)
        {
            return;
        }

        block.Loaded -= OnLoaded;
        block.Unloaded -= OnUnloaded;
        TextChanged.RemoveValueChanged(block, OnTextChanged);
        if (e.NewValue is true)
        {
            block.Loaded += OnLoaded;
            block.Unloaded += OnUnloaded;
            TextChanged.AddValueChanged(block, OnTextChanged);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        var block = (TextBlock)sender;
        TextChanged.RemoveValueChanged(block, OnTextChanged);
        TextChanged.AddValueChanged(block, OnTextChanged);
    }

    // Detached elements must not stay referenced by the descriptor table.
    private static void OnUnloaded(object sender, RoutedEventArgs e) => TextChanged.RemoveValueChanged((TextBlock)sender, OnTextChanged);

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (sender is TextBlock { IsVisible: true, Text.Length: > 0 } block && AutomationProperties.GetLiveSetting(block) != AutomationLiveSetting.Off)
        {
            var peer = UIElementAutomationPeer.FromElement(block) ?? UIElementAutomationPeer.CreatePeerForElement(block);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            Announcements++;
        }
    }
}
