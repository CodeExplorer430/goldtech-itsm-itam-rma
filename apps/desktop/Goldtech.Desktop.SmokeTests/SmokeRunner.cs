using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Views;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>
/// Drives the real MainWindow created by the real App startup path (demo composition, synthetic data). Chorded shortcuts are
/// verified by registration plus command execution, because synthesized key events cannot carry modifier state; unmodified keys also
/// go through the real input route. This is a programmatic UI smoke, not a substitute for an interactive human test.
/// </summary>
internal sealed partial class SmokeRunner(System.Windows.Application app, SmokeReport report, SmokeOptions options)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private MainWindow _window = null!;

    public async Task RunAsync()
    {
        CheckResources();
        if (app.MainWindow is not MainWindow window)
        {
            report.Fail("P2.window", "MainWindow created by App startup", "no MainWindow (startup failed or shut down)");
            return;
        }

        _window = window;
        await FlushAsync();
        report.Pass("P2.window", "MainWindow created and shown", $"{_window.ActualWidth:0}x{_window.ActualHeight:0}, loaded={_window.IsLoaded}");
        Capture("01-login");
        CheckFluentControls();
        if (options.Real)
        {
            await RunRealApiAsync();
            CheckScale();
            return;
        }

        await CheckLoginAndSignInAsync();
        await CheckQueueAndNavigationAsync();
        await CheckWorkspaceAsync();
        await CheckShortcutsAsync();
        await CheckModulesAsync();
        await CheckPageQualityAsync();
        await CheckHighContrastAsync();
        await CheckDarkThemeAsync();
        await CheckOsKeyDeliveryAsync();
        await CheckResizeAndFocusAsync();
        CheckScale();
    }

    private void CheckResources()
    {
        var merged = app.Resources.MergedDictionaries;
        var themes = merged.OfType<Wpf.Ui.Markup.ThemesDictionary>().Any();
        var controls = merged.OfType<Wpf.Ui.Markup.ControlsDictionary>().Any();
        var tokens = app.TryFindResource("Brush.Primary") is SolidColorBrush;
        var converter = app.TryFindResource("BoolToVisibility") is not null;
        Check("P1.resources", "WPF UI dictionaries, design tokens and converters loaded", themes && controls && tokens && converter,
            $"themes={themes} controls={controls} tokens={tokens} converter={converter}");
    }

    private void CheckFluentControls()
    {
        var fluentWindow = _window is Wpf.Ui.Controls.FluentWindow;
        var titleBar = Descendants<Wpf.Ui.Controls.TitleBar>(_window).Any();
        var uiTextBox = Descendants<Wpf.Ui.Controls.TextBox>(_window).Any();
        Check("P3.fluent", "WPF UI Fluent controls present in the visual tree", fluentWindow && titleBar && uiTextBox,
            $"FluentWindow={fluentWindow} TitleBar={titleBar} ui:TextBox={uiTextBox}");
    }

    private async Task CheckLoginAndSignInAsync(string user = "technician.demo", string passphrase = "synthetic-demo-password")
    {
        var login = Descendants<LoginView>(_window).FirstOrDefault();
        Check("P4.login-view", "Login view renders over the workbench when signed out", login is { IsVisible: true } && _window.Shell.ShowLogin,
            $"loginVisible={login?.IsVisible} showLogin={_window.Shell.ShowLogin}");
        if (login is null)
        {
            return;
        }

        var password = Descendants<PasswordBox>(login).FirstOrDefault();
        var signIn = Descendants<System.Windows.Controls.Button>(login).FirstOrDefault(b => AutomationProperties.GetName(b) == "Sign in");
        if (password is null || signIn is null)
        {
            report.Fail("P4.sign-in", "Login controls found", $"passwordBox={password is not null} signInButton={signIn is not null}");
            return;
        }

        _window.Shell.Login.Username = user;
        password.Password = passphrase;
        signIn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var signedIn = await WaitUntilAsync(() => !_window.Shell.ShowLogin);
        await FlushAsync();
        Check("P4.sign-in", "Sign-in through the real login view hides it and clears the password box", signedIn && password.Password.Length == 0,
            $"loginHidden={signedIn} passwordCleared={password.Password.Length == 0}");
    }

    private async Task CheckQueueAndNavigationAsync()
    {
        var shell = _window.Shell;
        var loaded = await WaitUntilAsync(() => shell.Queue.Tickets.Count > 0);
        var grid = Descendants<DataGrid>(_window).FirstOrDefault(g => AutomationProperties.GetName(g) == "Ticket queue");
        await FlushAsync();
        Check("P5.queue", "Work queue loads rows into the data grid", loaded && grid is { Items.Count: > 0 },
            $"viewModelRows={shell.Queue.Tickets.Count} gridRows={grid?.Items.Count}");
        Capture("02-queue");

        shell.Queue.SelectedTicket = shell.Queue.Tickets.FirstOrDefault(t => t.Id == DemoTicketApi.InProgressTicketId) ?? shell.Queue.Tickets.FirstOrDefault();
        var detailLoaded = await WaitUntilAsync(() => shell.Detail.HasTicket);
        Check("P5.select", "Selecting a row loads the ticket detail", detailLoaded, $"hasTicket={shell.Detail.HasTicket}");

        // The window has real focus on a live desktop, and KeyBinding matches against the physical Shift/Ctrl/Alt state.
        var released = await WaitUntilAsync(() => Keyboard.Modifiers == ModifierKeys.None);
        Press(Key.F2);
        var workspace = await WaitUntilAsync(() => shell.ShowWorkspace);
        await FlushAsync();
        Check("P5.nav-workspace", "F2 (real key route) opens the ticket workspace", workspace, $"showWorkspace={shell.ShowWorkspace} modifiersReleasedBeforePress={released}");
    }

    private async Task CheckWorkspaceAsync()
    {
        var page = Descendants<WorkspacePage>(_window).FirstOrDefault();
        var reported = page is null ? null : Descendants<System.Windows.Controls.TextBox>(page).FirstOrDefault(t => AutomationProperties.GetName(t) == "Original reported problem");
        var resolve = page is null ? null : Descendants<System.Windows.Controls.Button>(page).FirstOrDefault(b => AutomationProperties.GetName(b) == "Resolve ticket");
        await FlushAsync();
        Check("P6.workspace", "Workspace renders reported problem and a gated Resolve button", page is { IsVisible: true } && !string.IsNullOrWhiteSpace(reported?.Text) && resolve is { IsEnabled: false },
            $"visible={page?.IsVisible} reportedLen={reported?.Text?.Length} resolveEnabled={resolve?.IsEnabled}");
        Capture("03-workspace");
    }

    private async Task CheckShortcutsAsync()
    {
        var shell = _window.Shell;
        var f5 = Binding(Key.F5, ModifierKeys.None);
        var f2 = Binding(Key.F2, ModifierKeys.None);
        var altQ = Binding(Key.Q, ModifierKeys.Alt);
        var ctrlS = Binding(Key.S, ModifierKeys.Control);
        var ctrlEnter = Binding(Key.Enter, ModifierKeys.Control);
        var ctrlF = Binding(Key.F, ModifierKeys.Control);
        Check("P7.registered", "F5, F2, Alt+Q, Ctrl+S, Ctrl+Enter and Ctrl+F are registered with commands", new[] { f5, f2, altQ, ctrlS, ctrlEnter, ctrlF }.All(b => b?.Command is not null),
            $"F5={f5 is not null} F2={f2 is not null} Alt+Q={altQ is not null} Ctrl+S={ctrlS is not null} Ctrl+Enter={ctrlEnter is not null} Ctrl+F={ctrlF is not null}");

        Execute(altQ);
        Check("P7.alt-q", "Alt+Q command returns to the queue", await WaitUntilAsync(() => shell.ShowQueue), $"showQueue={shell.ShowQueue}");

        Execute(ctrlF);
        await FlushAsync();
        var search = Descendants<Wpf.Ui.Controls.TextBox>(_window).FirstOrDefault(t => AutomationProperties.GetName(t) == "Filter loaded tickets");
        Check("P7.ctrl-f", "Ctrl+F command moves logical focus to the queue filter", search is not null && ReferenceEquals(FocusManager.GetFocusedElement(_window), search),
            $"searchFound={search is not null}");

        Execute(f5);
        var refreshed = await WaitUntilAsync(() => !shell.Queue.IsLoading && shell.Queue.Tickets.Count > 0);
        Check("P7.f5", "F5 command refreshes the queue", refreshed, $"rows={shell.Queue.Tickets.Count}");

        var inProgress = shell.Queue.Tickets.FirstOrDefault(t => t.Id == DemoTicketApi.InProgressTicketId);
        shell.Queue.SelectedTicket = null;
        shell.Queue.SelectedTicket = inProgress;
        await WaitUntilAsync(() => shell.Detail.HasTicket && shell.Detail.CanDocument);
        shell.Detail.Findings = "Synthetic smoke finding";
        Execute(Binding(Key.F2, ModifierKeys.None));
        await WaitUntilAsync(() => shell.ShowWorkspace);
        Execute(ctrlS);
        var saved = await WaitUntilAsync(() => !shell.Detail.IsFindingsDirty && shell.Detail.History.Any(h => h.Action == "findings"));
        Check("P7.ctrl-s", "Ctrl+S command saves findings through the adapter", saved, $"dirty={shell.Detail.IsFindingsDirty}");

        var before = shell.Detail.WorkLogs.Count;
        shell.Detail.NewWorkLog = "Synthetic smoke work note";
        Execute(ctrlEnter);
        var added = await WaitUntilAsync(() => shell.Detail.WorkLogs.Count == before + 1);
        Check("P7.ctrl-enter", "Ctrl+Enter command adds a work log entry", added, $"workLogs={shell.Detail.WorkLogs.Count}");
    }

    private async Task CheckModulesAsync()
    {
        var shell = _window.Shell;
        Check("P8.modules-listed", "Asset repair and RMA modules are listed in the navigation", shell.Modules.Count == 2, $"modules={shell.Modules.Count}");
        foreach (var module in shell.Modules)
        {
            shell.OpenModuleCommand.Execute(module);
            await FlushAsync();
            var host = Descendants<System.Windows.Controls.ContentPresenter>(_window).FirstOrDefault(p => ReferenceEquals(p.Content, module.Content));
            var rendered = host is not null && Descendants<System.Windows.Controls.Control>(host).Any(c => c.IsVisible);
            Check($"P8.module-{module.Kind}", $"{module.Title} renders its template (capability {module.Capability.State})", shell.ShowModule && module.Capability.State == Goldtech.Desktop.Core.Capabilities.CapabilityState.Demo && rendered,
                $"showModule={shell.ShowModule} contentType={module.Content.GetType().Name} templateRendered={rendered}");
            Capture($"04-module-{module.Kind}");
        }

        Execute(Binding(Key.Q, ModifierKeys.Alt));
        Check("P8.back", "Alt+Q leaves the module and returns to the queue", await WaitUntilAsync(() => shell.ShowQueue && !shell.ShowModule), $"showQueue={shell.ShowQueue}");
    }

    /// <summary>
    /// Sends a real F5 through the OS input queue. A routed event raised in-process proves nothing about OS delivery, so this is
    /// recorded as INFO with the measured outcome: it depends on the host and must never gate or be read as native UI coverage.
    /// </summary>
    private async Task CheckOsKeyDeliveryAsync()
    {
        var received = 0;
        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5)
            {
                received++;
            }
        }

        var hwnd = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
        _window.PreviewKeyDown += OnKey;
        try
        {
            var focused = OsInput.TryFocus(hwnd);
            await FlushAsync();
            var sent = OsInput.SendKey(0x74); // VK_F5
            await WaitUntilAsync(() => received > 0);
            report.Info("P10.os-key", "Real OS-level F5 (SendInput) reaches the window; host dependent",
                $"focusRequested={focused} eventsAccepted={sent} f5Received={received} foregroundIsApp={OsInput.Foreground == hwnd}");
        }
        finally
        {
            _window.PreviewKeyDown -= OnKey;
        }
    }

    private async Task CheckResizeAndFocusAsync()
    {
        // The host may be smaller than the requested size (Wine virtual desktop, small display): expect clamping to the work area.
        var area = SystemParameters.WorkArea;
        var sizes = new[] { (1000.0, 600.0), (1280.0, 720.0), (1366.0, 768.0), (1440.0, 900.0), (1920.0, 1080.0), (2560.0, 1440.0) };
        var detail = new List<string>();
        var ok = true;
        foreach (var (w, h) in sizes)
        {
            _window.Width = w;
            _window.Height = h;
            _window.UpdateLayout();
            await FlushAsync();
            var grid = Descendants<DataGrid>(_window).FirstOrDefault(g => AutomationProperties.GetName(g) == "Ticket queue");
            var expected = Math.Min(w, area.Width);
            var fits = _window.ActualWidth >= expected - 2 && _window.ActualWidth <= Math.Max(expected, w) + 32 && grid is { ActualHeight: > 20 };
            ok &= fits;
            detail.Add($"{w:0}x{h:0}->actual {_window.ActualWidth:0}x{_window.ActualHeight:0}{(w > area.Width ? " (clamped by work area)" : string.Empty)} gridH={grid?.ActualHeight:0}");
        }

        Check("P8.resize", "Window resizes (clamped to the work area) with the queue grid still laid out", ok, $"workArea={area.Width:0}x{area.Height:0}; " + string.Join("; ", detail));
        Capture("04-resized");
        var focused = FocusManager.GetFocusedElement(_window);
        report.Info("P8.focus", "Logical focus after navigation", focused?.GetType().Name ?? "none");
        report.Info("P8.active", "Window activation state (depends on the host window manager)", $"isActive={_window.IsActive}");
    }

    private void CheckScale()
    {
        var dpi = VisualTreeHelper.GetDpi(_window);
        var detail = $"dpiScale={dpi.DpiScaleX:0.00} ({dpi.PixelsPerInchX:0} ppi)";
        if (options.ExpectedScale is { } expected)
        {
            Check("P9.scale", $"Reported display scale matches the expected {expected:0.##}x", Math.Abs(dpi.DpiScaleX - expected) < 0.05, detail);
        }
        else
        {
            report.Info("P9.scale", "Reported display scale (no expectation given)", detail);
        }
    }

    private void Check(string id, string name, bool passed, string detail)
    {
        if (passed)
        {
            report.Pass(id, name, detail);
        }
        else
        {
            report.Fail(id, name, detail);
        }
    }

    private KeyBinding? Binding(Key key, ModifierKeys modifiers) =>
        _window.InputBindings.OfType<KeyBinding>().FirstOrDefault(b => b.Key == key && b.Modifiers == modifiers);

    private static void Execute(KeyBinding? binding)
    {
        if (binding?.Command is { } command && command.CanExecute(binding.CommandParameter))
        {
            command.Execute(binding.CommandParameter);
        }
    }

    /// <summary>Unmodified key through the real routed-input path (CommandManager input-binding translation).</summary>
    private void Press(Key key)
    {
        var source = PresentationSource.FromVisual(_window);
        if (source is null)
        {
            report.Fail("input", "Window has a presentation source for key input", "null");
            return;
        }

        var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.KeyDownEvent };
        _window.RaiseEvent(args);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    private async Task FlushAsync() => await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);

    private static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        var end = DateTime.UtcNow + Wait;
        while (DateTime.UtcNow < end)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50);
        }

        return condition();
    }

    private void Capture(string name)
    {
        try
        {
            if (_window.Content is not FrameworkElement root || root.ActualWidth < 1 || root.ActualHeight < 1)
            {
                report.Fail($"shot.{name}", "Screenshot source has a size", "zero size");
                return;
            }

            foreach (var element in Descendants<FrameworkElement>(_window).Where(e => e.HasAnimatedProperties))
            {
                element.BeginAnimation(UIElement.OpacityProperty, null); // shoot the settled page, not the middle of its fade
            }

            var dpi = VisualTreeHelper.GetDpi(root);
            var width = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX);
            var height = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
            var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(_window); // the window, so its background is in the picture
            var pixels = new byte[width * height * 4];
            bitmap.CopyPixels(pixels, width * 4, 0);
            var distinct = new HashSet<int>();
            for (var i = 0; i < pixels.Length && distinct.Count < 64; i += 4 * 97)
            {
                distinct.Add(BitConverter.ToInt32(pixels, i));
            }

            Directory.CreateDirectory(options.OutDir);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(Path.Combine(options.OutDir, name + ".png")))
            {
                encoder.Save(stream);
            }

            Check($"shot.{name}", "Rendered a non-blank screenshot", distinct.Count >= 8, $"{width}x{height}, sampledColors={distinct.Count}");
        }
        catch (Exception ex)
        {
            report.Fail($"shot.{name}", "Screenshot capture", ex.GetType().Name + ": " + ex.Message);
        }
    }
}
