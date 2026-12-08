using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Goldtech.Desktop.Core.Composition;

namespace Goldtech.Desktop;

public partial class App : Application
{
    private WorkbenchBuild? _build;
    private bool _reportingError;
    private int _failures;
    private long _lastFailure;

    /// <summary>Light or high-contrast tokens; created at startup and also driven by the smoke harness.</summary>
    public ThemeService Theme { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Theme = new ThemeService(this);
        Theme.Attach();
        // Written by the GoldtechApprovedApiOrigins build property; absent means loopback only.
        var approvedOrigins = typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "GoldtechApprovedApiOrigins")?.Value;
        var build = WorkbenchServices.Build(e.Args, Environment.GetEnvironmentVariable, AppContext.BaseDirectory, approvedOrigins);
        if (build.Services is null)
        {
            MessageBox.Show(build.Problem, "Goldtech Technical Service Workbench: configuration", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _build = build;
        new MainWindow(build.Shell).Show();
        DispatcherUnhandledException += OnUnhandledException;
        SessionEnding += (_, args) => args.Cancel = MainWindow is MainWindow window && !window.ConfirmEndSession();
    }

    // Keep the window, and with it the technician's unsaved input. The text is fixed: exception messages can carry record
    // content. Subscribed only once the window is up, so a startup failure still ends the process instead of hiding it.
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (_reportingError)
        {
            e.Handled = true;
            _build!.Shell.Errors.Record();
            return;
        }

        // A failure that comes straight back after each dismissal (layout, rendering) would trap the user: let the app end.
        _failures = Environment.TickCount64 - _lastFailure < 10_000 ? _failures + 1 : 1;
        if (_failures > 3)
        {
            return;
        }

        e.Handled = true;
        _build!.Shell.Errors.Record();

        _reportingError = true;
        MessageBox.Show(
            "Something went wrong. Your unsaved input is still on screen. Check whether your last action was saved before repeating it.",
            "Goldtech Technical Service Workbench", MessageBoxButton.OK, MessageBoxImage.Error);
        _lastFailure = Environment.TickCount64;
        _reportingError = false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _build?.Dispose();
        base.OnExit(e);
    }
}
