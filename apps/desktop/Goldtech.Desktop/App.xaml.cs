using System.Windows;
using Goldtech.Desktop.Core.Composition;

namespace Goldtech.Desktop;

public partial class App : Application
{
    private WorkbenchBuild? _build;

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
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _build?.Dispose();
        base.OnExit(e);
    }
}
