using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Goldtech.Desktop.Core.Composition;

/// <summary>The built object graph, or the reason the app cannot start. Dispose to release the HTTP client.</summary>
public sealed class WorkbenchBuild(ServiceProvider? services, bool isDemo, string? problem) : IDisposable
{
    public ServiceProvider? Services { get; } = services;

    /// <summary>True only when the user launched with the explicit demo flag.</summary>
    public bool IsDemo { get; } = isDemo;

    public string? Problem { get; } = problem;

    public ShellViewModel Shell => Services!.GetRequiredService<ShellViewModel>();

    public void Dispose() => Services?.Dispose();
}

/// <summary>
/// Single composition root shared by the app and the smoke harness. The real HTTP adapters are the default. Synthetic data is
/// available only with an explicit <see cref="DemoFlag"/>; a bad API address or any API failure never switches to demo data.
/// </summary>
public static class WorkbenchServices
{
    public const string DemoFlag = "--demo";
    public const string DefaultApiAddress = "https://localhost:7443/";

    public static WorkbenchBuild Build(IEnumerable<string> args, Func<string, string?> getEnvironmentVariable)
    {
        var services = new ServiceCollection();
        services.AddSingleton<SessionState>();

        string notice;
        string server;
        var demo = args.Contains(DemoFlag, StringComparer.OrdinalIgnoreCase);
        if (demo)
        {
            services.AddSingleton<ITicketApi, DemoTicketApi>();
            services.AddSingleton<IAuthApi, DemoAuthApi>();
            notice = "DEMO MODE: synthetic data, not connected to the Goldtech API. Sign in as technician.demo with any password.";
            server = "demo (no network)";
        }
        else
        {
            var options = ApiOptions.TryCreate(getEnvironmentVariable(ApiOptions.EnvironmentVariable) ?? DefaultApiAddress, out var problem);
            if (options is null)
            {
                return new WorkbenchBuild(null, false, problem);
            }

            services.AddSingleton(sp => new HttpClient(new BearerHandler(sp.GetRequiredService<SessionState>(), options.BaseAddress)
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

        // One line per module. A module registers a real adapter or demo content only when its API exists (or --demo is explicit);
        // otherwise it is unavailable and the shell says so. Nothing here ever falls back from real to demo.
        AddUnavailable(services, ModuleKind.Assets, "Internal asset repair", "The backend has not published asset or repair endpoints yet (contract request: issue 8).");
        AddUnavailable(services, ModuleKind.Rma, "RMA technical assessment", "The backend has not published RMA assessment endpoints yet (contract request: issue 9).");
        services.AddSingleton(sp =>
        {
            var catalog = new CapabilityCatalog();
            foreach (var module in sp.GetServices<WorkbenchModule>())
            {
                catalog.Set(module.Kind, module.Capability);
            }

            return catalog.Set(ModuleKind.AiDraft, ModuleCapability.Unavailable("The backend has not published the AI draft endpoint yet (contract request: issue 10). Manual editing is unaffected."));
        });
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
            server,
            sp.GetServices<WorkbenchModule>().ToList()));
        return new WorkbenchBuild(services.BuildServiceProvider(), demo, null);
    }

    private static void AddUnavailable(IServiceCollection services, ModuleKind kind, string title, string reason) =>
        services.AddSingleton(WorkbenchModule.Unavailable(kind, title, reason));
}
