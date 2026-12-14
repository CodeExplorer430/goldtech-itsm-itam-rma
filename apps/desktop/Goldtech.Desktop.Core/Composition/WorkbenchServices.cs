using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.Rma;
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

    public static WorkbenchBuild Build(IEnumerable<string> args, Func<string, string?> getEnvironmentVariable, string? settingsFolder = null, string? approvedOrigins = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<SessionState>();
        services.AddSingleton<ServerActivity>();

        string notice;
        string server;
        Uri? apiOrigin = null;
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
            var options = ApiOptions.Resolve(getEnvironmentVariable(ApiOptions.EnvironmentVariable), settingsFolder, DefaultApiAddress, approvedOrigins, out var problem);
            if (options is null)
            {
                return new WorkbenchBuild(null, false, problem);
            }

            apiOrigin = options.BaseAddress;
            services.AddSingleton(sp => new HttpClient(new BearerHandler(sp.GetRequiredService<SessionState>(), options.BaseAddress)
            {
                InnerHandler = new ActivityHandler(sp.GetRequiredService<ServerActivity>())
                {
                    InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false },
                },
            })
            {
                BaseAddress = options.BaseAddress,
                Timeout = TimeSpan.FromSeconds(90), // a sleeping hosted API and database can take a minute to answer
            });
            services.AddSingleton<ITicketApi>(sp => new HttpTicketApi(sp.GetRequiredService<HttpClient>()));
            services.AddSingleton<IAuthApi>(sp => new HttpAuthApi(sp.GetRequiredService<HttpClient>()));
            notice = string.Empty;
            server = options.BaseAddress.Authority;
        }

        var approvedOriginList = (approvedOrigins ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var portalEnv = getEnvironmentVariable(PortalLinks.EnvironmentVariable);
        var manualIntakeUri = PortalLinks.ResolveManualIntakeUri(portalEnv, settingsFolder, apiOrigin, approvedOrigins);
        var forgotPasswordUri = PortalLinks.ResolvePortalUri(apiOrigin, PortalLinks.ForgotPasswordPath, portalEnv, settingsFolder, approvedOrigins);
        var accountSecurityUri = PortalLinks.ResolvePortalUri(apiOrigin, PortalLinks.AccountSecurityPath, portalEnv, settingsFolder, approvedOrigins);

        // Each module is a real adapter or demo content only when its API exists (or --demo is explicit); otherwise it is
        // unavailable and the shell says so. Nothing here ever falls back from real to demo.
        services.AddSingleton(sp => AssetRepairModule.Create(demo, sp.GetRequiredService<SessionState>(), demo ? null : sp.GetRequiredService<HttpClient>()));
        services.AddSingleton(sp => RmaAssessmentModule.Create(demo, sp.GetRequiredService<SessionState>(), demo ? null : sp.GetRequiredService<HttpClient>()));
        services.AddSingleton(sp => AiDraftServices.Create(demo, demo ? null : sp.GetRequiredService<HttpClient>()));
        services.AddSingleton(sp =>
        {
            var catalog = new CapabilityCatalog();
            foreach (var module in sp.GetServices<WorkbenchModule>())
            {
                catalog.Set(module.Kind, module.Capability);
            }

            return catalog.Set(ModuleKind.AiDraft, sp.GetRequiredService<AiDraftServices>().Capability);
        });
        services.AddSingleton<WorkQueueViewModel>();
        services.AddSingleton(sp => new TicketDetailViewModel(sp.GetRequiredService<ITicketApi>(), sp.GetRequiredService<SessionState>(), sp.GetRequiredService<AiDraftServices>()));
        services.AddSingleton<LoginViewModel>();
        services.AddSingleton(sp => new ShellViewModel(
            sp.GetRequiredService<WorkQueueViewModel>(),
            sp.GetRequiredService<TicketDetailViewModel>(),
            sp.GetRequiredService<LoginViewModel>(),
            sp.GetRequiredService<SessionState>(),
            sp.GetRequiredService<IAuthApi>(),
            notice,
            server,
            sp.GetServices<WorkbenchModule>().ToList(),
            sp.GetRequiredService<ServerActivity>(),
            manualIntakeUri,
            forgotPasswordUri,
            accountSecurityUri,
            approvedOriginList,
            apiOrigin));
        return new WorkbenchBuild(services.BuildServiceProvider(), demo, null);
    }
}
