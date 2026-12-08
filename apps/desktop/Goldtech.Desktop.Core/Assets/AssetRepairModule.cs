using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Modules;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Navigation entry for internal assets and component changes. Real mode uses the HTTP adapter for the published asset contract
/// and needs the shared authenticated <see cref="HttpClient"/>; without one the module is unavailable. Demo content is created
/// only for the explicit --demo flag; nothing ever falls back from real to demo.
/// </summary>
public static class AssetRepairModule
{
    public const string Title = "Internal asset repair";

    public const string UnavailableReason = "API client not configured";

    public const string DemoReason = "DEMO: synthetic internal assets served by an in-memory adapter that imitates the published asset contract. Not connected to the Goldtech API.";

    public static WorkbenchModule Create(bool demo, SessionState? session = null, HttpClient? http = null)
    {
        if (demo)
        {
            return new WorkbenchModule(ModuleKind.Assets, Title, ModuleCapability.Demo(DemoReason), new AssetRepairViewModel(new DemoAssetRepairApi(), session));
        }

        return http is null
            ? WorkbenchModule.Unavailable(ModuleKind.Assets, Title, UnavailableReason)
            : new WorkbenchModule(ModuleKind.Assets, Title, ModuleCapability.Available(), new AssetRepairViewModel(new HttpAssetRepairApi(http), session));
    }
}
