using System.Windows;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Goldtech.Desktop;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var services = new ServiceCollection();
        services.AddSingleton<SessionState>();

        // MOCK data source until the API publishes a contract (see docs/contract-requests.md).
        services.AddSingleton<ITicketApi, FakeTicketApi>();
        services.AddSingleton<WorkQueueViewModel>();
        services.AddSingleton<TicketDetailViewModel>();
        services.AddSingleton(sp => new ShellViewModel(
            sp.GetRequiredService<WorkQueueViewModel>(),
            sp.GetRequiredService<TicketDetailViewModel>(),
            sp.GetRequiredService<SessionState>(),
            "MOCK DATA: not connected to the Goldtech API. Changes are not saved anywhere."));
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();

        var window = _services.GetRequiredService<MainWindow>();
        window.Show();
        _ = window.Shell.Queue.RefreshCommand.ExecuteAsync(null);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
