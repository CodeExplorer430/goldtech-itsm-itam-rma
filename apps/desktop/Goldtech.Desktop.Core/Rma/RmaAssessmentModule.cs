using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Registration of the RMA technical assessment module. Real mode uses the published product-service API through the shared
/// authenticated HttpClient; synthetic content exists only with the explicit demo flag. Real mode never falls back to demo.
/// </summary>
public static class RmaAssessmentModule
{
    public const string Title = "RMA technical assessment";
    public const string NoClientReason = "API client not configured";
    public const string DemoReason = "DEMO: synthetic RMA fixtures selected with --demo. Nothing here reaches a server.";

    public static WorkbenchModule Create(bool demo, SessionState? session, HttpClient? http)
    {
        if (demo)
        {
            return new WorkbenchModule(ModuleKind.Rma, Title, ModuleCapability.Demo(DemoReason), new RmaWorkbenchViewModel(new DemoRmaAssessmentApi(), isDemo: true, session));
        }

        return http is null
            ? WorkbenchModule.Unavailable(ModuleKind.Rma, Title, NoClientReason)
            : new WorkbenchModule(ModuleKind.Rma, Title, ModuleCapability.Available(), new RmaWorkbenchViewModel(new HttpRmaAssessmentApi(http), isDemo: false, session));
    }
}
