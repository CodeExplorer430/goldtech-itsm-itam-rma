using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>
/// Registration of the RMA technical assessment module. The API is PROPOSED (issue #9), so real mode is always Unavailable;
/// synthetic content exists only with the explicit demo flag. Real mode never falls back to demo content.
/// </summary>
public static class RmaAssessmentModule
{
    public const string Title = "RMA technical assessment";
    public const string UnavailableReason = "The backend has not published RMA assessment endpoints yet (contract request: issue 9).";
    public const string DemoReason = "DEMO: synthetic RMA fixtures selected with --demo. The RMA API is proposed (issue 9) and not published.";

    public static WorkbenchModule Create(bool demo) => Create(demo, null);

    public static WorkbenchModule Create(bool demo, SessionState? session) =>
        demo
            ? new WorkbenchModule(ModuleKind.Rma, Title, ModuleCapability.Demo(DemoReason), new RmaWorkbenchViewModel(new DemoRmaAssessmentApi(), isDemo: true, session))
            : WorkbenchModule.Unavailable(ModuleKind.Rma, Title, UnavailableReason);
}
