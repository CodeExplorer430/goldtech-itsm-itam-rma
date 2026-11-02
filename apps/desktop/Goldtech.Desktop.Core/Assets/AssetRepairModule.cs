using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Navigation entry for internal asset repair. Real mode is Unavailable because the contract is only PROPOSED (issue #8) and
/// no HTTP adapter exists. Demo content is created only for the explicit --demo flag; nothing falls back from real to demo.
/// </summary>
public static class AssetRepairModule
{
    public const string Title = "Internal asset repair";

    public const string UnavailableReason = "The backend has not published asset or repair endpoints yet (contract request: issue 8).";

    public const string DemoReason = "DEMO: synthetic internal assets and a proposed (unpublished) repair contract. Not connected to the Goldtech API.";

    public static WorkbenchModule Create(bool demo, SessionState? session = null) =>
        demo
            ? new WorkbenchModule(ModuleKind.Assets, Title, ModuleCapability.Demo(DemoReason), new AssetRepairViewModel(new DemoAssetRepairApi(), session))
            : WorkbenchModule.Unavailable(ModuleKind.Assets, Title, UnavailableReason);
}
