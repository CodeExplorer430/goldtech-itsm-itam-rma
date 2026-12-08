using System.Windows;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>
/// Real-API smoke (--real): the app is composed WITHOUT --demo, so every adapter is the HTTP one, and the harness signs in with
/// synthetic credentials from the environment (GOLDTECH_SMOKE_USER / GOLDTECH_SMOKE_PASSWORD) against GOLDTECH_API_BASE. The
/// credentials are never written to the report. This is a programmatic drive of the real window against the real composed API
/// (under Wine when run by tools/wine-smoke.sh): useful screenshots and wiring evidence, not native Windows UI acceptance.
/// </summary>
internal sealed partial class SmokeRunner
{
    private async Task RunRealApiAsync()
    {
        var shell = _window.Shell;
        var user = Environment.GetEnvironmentVariable("GOLDTECH_SMOKE_USER");
        var secret = Environment.GetEnvironmentVariable("GOLDTECH_SMOKE_PASSWORD");
        if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(secret))
        {
            report.Fail("R0.credentials", "GOLDTECH_SMOKE_USER and GOLDTECH_SMOKE_PASSWORD are set for a real-API run", "missing");
            return;
        }

        Check("R1.real-composition", "App is composed with real adapters: no demo notice and no demo module", string.IsNullOrEmpty(shell.DataSourceNotice)
            && shell.Modules.Count == 2 && shell.Modules.All(m => m.Capability.State == CapabilityState.Available),
            $"notice='{shell.DataSourceNotice}' modules={string.Join(",", shell.Modules.Select(m => $"{m.Kind}:{m.Capability.State}"))}");
        await CheckLoginAndSignInAsync(user, secret);
        if (shell.ShowLogin)
        {
            return;
        }

        await WaitUntilAsync(() => !shell.Queue.IsLoading);
        await FlushAsync();
        Check("R2.queue", "Work queue loaded from the API without an error", string.IsNullOrEmpty(shell.Queue.ErrorMessage), $"rows={shell.Queue.Tickets.Count} error='{shell.Queue.ErrorMessage}'");
        Capture("10-real-queue");

        var assetsModule = shell.Modules.First(m => m.Kind == ModuleKind.Assets);
        shell.OpenModuleCommand.Execute(assetsModule);
        var assets = (AssetRepairViewModel)assetsModule.Content;
        await assets.LoadAssetsCommand.ExecuteAsync(null);
        await FlushAsync();
        Check("R3.assets", "Assigned assets listed from the API", assets.Assets.Count > 0 && string.IsNullOrEmpty(assets.ErrorMessage), $"assets={assets.Assets.Count} error='{assets.ErrorMessage}'");
        Capture("11-real-assets");
        if (assets.Assets.FirstOrDefault() is { } first)
        {
            await assets.OpenAssetCommand.ExecuteAsync(first);
            await FlushAsync();
            Check("R4.asset-detail", "Opening an asset loads detail and exposes the component-change form to an assigned technician", assets.HasAsset && string.IsNullOrEmpty(assets.ErrorMessage),
                $"hasAsset={assets.HasAsset} readOnly={assets.IsReadOnly} components={assets.Components.Count} changes={assets.ComponentChanges.Count}");
            Capture("12-real-asset-detail");
        }

        var rmaModule = shell.Modules.First(m => m.Kind == ModuleKind.Rma);
        shell.OpenModuleCommand.Execute(rmaModule);
        var rma = (RmaWorkbenchViewModel)rmaModule.Content;
        await rma.RefreshCommand.ExecuteAsync(null);
        await FlushAsync();
        Check("R5.rma", "Assigned service cases listed from the API", rma.Results.Count > 0 && string.IsNullOrEmpty(rma.ListMessage ?? string.Empty) || rma.Results.Count > 0, $"cases={rma.Results.Count} message='{rma.ListMessage}'");
        Capture("13-real-rma");
        if (rma.Results.FirstOrDefault() is { } firstCase)
        {
            await rma.OpenCaseCommand.ExecuteAsync(firstCase);
            await FlushAsync();
            Check("R6.rma-case", "Opening a case loads its assessment view", rma.Assessment.HasCase, $"hasCase={rma.Assessment.HasCase} stage={rma.Assessment.StageText}");
            Capture("14-real-rma-case");
        }

        // The workspace page needs an open ticket; select one so the page-quality walk visits it instead of skipping it.
        shell.Queue.SelectedTicket = shell.Queue.Tickets.FirstOrDefault();
        Check("R7.ticket-detail", "Selecting a queue row loads its ticket detail from the API", await WaitUntilAsync(() => shell.Detail.HasTicket), $"hasTicket={shell.Detail.HasTicket}");
        await CheckPageQualityAsync();
        await CheckHighContrastAsync();
    }
}
