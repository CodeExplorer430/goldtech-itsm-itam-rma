using System.Net.Http;
using System.Windows;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Goldtech.Desktop;

public partial class App : Application
{
    private const string DefaultApiAddress = "https://localhost:7443/";
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var services = new ServiceCollection();
        services.AddSingleton<SessionState>();

        string notice;
        string server;
        if (e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase))
        {
            // Explicit demo preview only: synthetic in-memory data, no network.
            services.AddSingleton<ITicketApi, DemoTicketApi>();
            services.AddSingleton<IAuthApi, DemoAuthApi>();
            notice = "DEMO MODE: synthetic data, not connected to the Goldtech API. Sign in as technician.demo with any password.";
            server = "demo (no network)";
        }
        else
        {
            var options = ApiOptions.TryCreate(Environment.GetEnvironmentVariable(ApiOptions.EnvironmentVariable) ?? DefaultApiAddress, out var problem);
            if (options is null)
            {
                MessageBox.Show(problem, "Goldtech Workbench configuration", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }

            services.AddSingleton(sp => new HttpClient(new BearerHandler(sp.GetRequiredService<SessionState>())
            {
                InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false },
            })
            {
                BaseAddress = options.BaseAddress,
                Timeout = TimeSpan.FromSeconds(30),
            });
            services.AddSingleton<ITicketApi>(sp => new HttpTicketApi(sp.GetRequiredService<HttpClient>()));
            services.AddSingleton<IAuthApi>(sp => new HttpAuthApi(sp.GetRequiredService<HttpClient>()));
            notice = string.Empty;
            server = options.BaseAddress.Authority;
        }

        services.AddSingleton<WorkQueueViewModel>();
        services.AddSingleton<TicketDetailViewModel>();
        services.AddSingleton<LoginViewModel>();
        services.AddSingleton(sp => new ShellViewModel(
            sp.GetRequiredService<WorkQueueViewModel>(),
            sp.GetRequiredService<TicketDetailViewModel>(),
            sp.GetRequiredService<LoginViewModel>(),
            sp.GetRequiredService<SessionState>(),
            sp.GetRequiredService<IAuthApi>(),
            notice,
            server));
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();
        _services.GetRequiredService<MainWindow>().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
