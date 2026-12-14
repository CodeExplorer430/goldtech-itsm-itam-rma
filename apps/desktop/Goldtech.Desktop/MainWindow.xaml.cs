using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;
using Wpf.Ui.Controls;

namespace Goldtech.Desktop;

public partial class MainWindow : FluentWindow
{
    /// <summary>Below this width the navigation rail shows icons only, so the page keeps its two columns.</summary>
    public const double CompactBelowWidth = 1180;

    public static readonly DependencyProperty IsCompactProperty =
        DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        private set => SetValue(IsCompactProperty, value);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        IsCompact = sizeInfo.NewSize.Width < CompactBelowWidth;
    }

    public MainWindow(ShellViewModel shell)
    {
        Shell = shell;
        DataContext = shell;
        InitializeComponent();
        // At 125% or 150% scaling a small screen is narrower or shorter than the design minimum; the window must still fit it.
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        // Ctrl+F focuses the queue filter; this is view focus behavior, not business logic.
        InputBindings.Add(new KeyBinding(new FocusSearchCommand(this), Key.F, ModifierKeys.Control));
        shell.PropertyChanged += OnShellChanged;
    }

    // After a section or module switch, or after sign-in, the previously focused control is hidden, so keyboard and screen-reader users
    // would be left outside the new page. Move focus into the page that just appeared.
    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        FadeInPage(e.PropertyName);
        if (e.PropertyName is nameof(ShellViewModel.ShowWorkspace) or nameof(ShellViewModel.ShowModule) or nameof(ShellViewModel.ActiveModule)
            or nameof(ShellViewModel.ShowLogin))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                FrameworkElement? page = Shell.ShowModule ? ModuleHost : Shell.ShowWorkspace ? WorkspaceHost : null;
                if (Shell.ShowLogin)
                {
                    return; // the login view focuses itself
                }

                if (page is null)
                {
                    // Leave focus alone if something on the queue already took it (Ctrl+F right after Alt+Q).
                    if (!(FocusManager.GetFocusedElement(this) is Visual focused && QueuePage.IsAncestorOf(focused)))
                    {
                        QueuePage.FocusQueue();
                    }
                }
                else
                {
                    // A page with nothing focusable (read-only ticket, empty list) still takes focus so it does not stay on a hidden control.
                    if (FirstFocusable(page) is { } first)
                    {
                        first.Focus();
                    }
                    else
                    {
                        page.Focusable = true;
                        page.Focus();
                    }
                }
            });
        }
    }

    // Crisp page switch transition (opacity + subtle vertical settle). Disabled automatically when Windows animations are off or High Contrast is active.
    private void FadeInPage(string? property)
    {
        FrameworkElement? page = property switch
        {
            nameof(ShellViewModel.ShowQueue) when Shell.ShowQueue => QueuePage,
            nameof(ShellViewModel.ShowWorkspace) when Shell.ShowWorkspace => WorkspaceHost,
            nameof(ShellViewModel.ShowModule) or nameof(ShellViewModel.ActiveModule) when Shell.ShowModule => ModuleHost,
            _ => null,
        };
        if (page is not null && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = TimeSpan.FromMilliseconds(180);
            if (page.RenderTransform is not TranslateTransform translate)
            {
                translate = new TranslateTransform();
                page.RenderTransform = translate;
            }

            page.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        }
    }

    private static Control? FirstFocusable(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Control { IsTabStop: true, Focusable: true, IsEnabled: true, IsVisible: true } control)
            {
                return control;
            }

            if (FirstFocusable(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    public ShellViewModel Shell { get; }

    /// <summary>Asks before unsaved input is thrown away. The smoke harness stubs it except in its checks of this real dialog.</summary>
    public Func<bool> ConfirmDiscard { get; set; } = () => System.Windows.MessageBox.Show(
        "There is unsaved input. It will be lost.\n\nDiscard it?", "Goldtech Technical Service Workbench",
        System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;

    private bool _discardAccepted;
    private bool _logoutStarted;

    private bool MayDiscard() => _discardAccepted || !Shell.HasUnsavedInput || ConfirmDiscard();

    // Windows waits for this answer and the process ends soon after, so log-off gets a shorter limit than closing the window.
    private static readonly TimeSpan LogOffLimit = TimeSpan.FromSeconds(2);

    /// <summary>Windows is logging off or shutting down. False keeps the session so the technician can save first.</summary>
    public bool ConfirmEndSession()
    {
        if (!(_discardAccepted = MayDiscard())) // remembered so closing does not ask again
        {
            return false;
        }

        // The one bounded wait on the UI thread: without it the process is gone before the request leaves. The request runs on
        // the thread pool, so it cannot deadlock on this thread.
        _logoutStarted = true;
        Task.Run(() => Shell.EndServerSessionAsync(LogOffLimit)).Wait(LogOffLimit);
        return true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !MayDiscard();
        base.OnClosing(e);
        if (e.Cancel || _logoutStarted || !Shell.HasServerSession)
        {
            return;
        }

        // Close once more after the server was told. The wait is bounded and does not block, and a second close is never refused.
        _logoutStarted = _discardAccepted = true;
        e.Cancel = true;
        _ = LogOutThenCloseAsync();
    }

    private async Task LogOutThenCloseAsync()
    {
        await Dispatcher.Yield(); // Hide and Close are not allowed while OnClosing is still running
        Hide();
        await Shell.EndServerSessionAsync();
        Close();
    }

    private async void OnSignOutClick(object sender, RoutedEventArgs e)
    {
        if (Shell.SignOutCommand.CanExecute(null) && MayDiscard())
        {
            await Shell.SignOutCommand.ExecuteAsync(null);
        }
    }

    private void OnRecordRequestWebClick(object sender, RoutedEventArgs e)
    {
        if (!Shell.CanOpenManualIntake)
        {
            return;
        }

        OpenPortalLink(
            Shell.ManualIntakeUri,
            PortalLinks.ManualIntakePath,
            "Could not open the browser for manual intake. Open the Web Portal directly instead.");
    }

    private void OnMyAccountWebClick(object sender, RoutedEventArgs e)
    {
        if (!Shell.CanOpenAccountSecurity)
        {
            return;
        }

        OpenPortalLink(
            Shell.AccountSecurityUri,
            PortalLinks.AccountSecurityPath,
            "Could not open the browser for account settings. Open the Web Portal directly instead.");
    }

    private void OpenPortalLink(Uri? candidate, string expectedPath, string failureMessage)
    {
        if (!Shell.TryValidatePortalLink(candidate, expectedPath, out var safeUri) || safeUri is null)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = safeUri.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            System.Windows.MessageBox.Show(
                failureMessage,
                "Goldtech Technical Service Workbench",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
        }
    }

    private sealed class FocusSearchCommand(MainWindow window) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => window.Shell.ShowQueue && !window.Shell.ShowLogin;

        public void Execute(object? parameter) => window.QueuePage.FocusSearch();
    }
}
