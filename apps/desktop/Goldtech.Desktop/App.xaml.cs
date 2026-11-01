using System.Windows;
using Goldtech.Desktop.Core.Composition;

namespace Goldtech.Desktop;

public partial class App : Application
{
    private WorkbenchBuild? _build;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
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
