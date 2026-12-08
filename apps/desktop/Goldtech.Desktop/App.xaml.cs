using System.Windows;
using System.Windows.Threading;
using Goldtech.Desktop.Core.Composition;

namespace Goldtech.Desktop;

public partial class App : Application
{
    private WorkbenchBuild? _build;
    private bool _reportingError;

    /// <summary>Light or high-contrast tokens; created at startup and also driven by the smoke harness.</summary>
    public ThemeService Theme { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Theme = new ThemeService(this);
        Theme.Attach();
        var build = WorkbenchServices.Build(e.Args, Environment.GetEnvironmentVariable);
        if (build.Services is null)
        {
            MessageBox.Show(build.Problem, "Goldtech Workbench configuration", MessageBoxButton.OK, MessageBoxImage.Error);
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
        e.Handled = true;
        if (_reportingError)
        {
            return;
        }

        _reportingError = true;
        MessageBox.Show(
            "Something went wrong. Your unsaved input is still on screen. Check whether your last action was saved before repeating it.",
            "Goldtech Workbench", MessageBoxButton.OK, MessageBoxImage.Error);
        _reportingError = false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _build?.Dispose();
        base.OnExit(e);
    }
}
