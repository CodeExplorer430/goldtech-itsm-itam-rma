using System.Windows.Threading;
using Goldtech.Desktop.SmokeTests;

// Usage: Goldtech.Desktop.SmokeTests.exe --demo [--out <dir>] [--timeout-seconds N] [--expect-scale 1|1.5]
// Exit codes: 0 all checks passed, 2 a check failed, 3 fatal/unhandled error, 4 watchdog timeout. Never 0 on a silent failure.
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var options = SmokeOptions.Parse(args);
        var report = new SmokeReport(options);
        report.RecordRuntime();

        using var watchdog = new Timer(
            _ =>
            {
                report.Fail("watchdog", "Run exceeded its time limit", options.Timeout.ToString());
                report.Finish("TIMEOUT");
                Environment.Exit(4);
            },
            null,
            options.Timeout,
            Timeout.InfiniteTimeSpan);

        try
        {
            TrustTestCertificate(options);
            var app = new Goldtech.Desktop.App();
            app.InitializeComponent();
            report.Pass("P1.app", "WPF Application created and App.xaml resources loaded");
            app.Startup += (_, _) => _ = app.Dispatcher.InvokeAsync(
                async () =>
                {
                    try
                    {
                        await new SmokeRunner(app, report, options).RunAsync();
                    }
                    catch (Exception ex)
                    {
                        report.Fail("unhandled", "Unhandled exception in smoke run", ex.ToString());
                    }
                    finally
                    {
                        report.Finish(report.HasFailures ? "FAIL" : "PASS");
                        app.Shutdown(report.ExitCode);
                    }
                },
                DispatcherPriority.ApplicationIdle);
            app.Run();
            return report.ExitCode;
        }
        catch (Exception ex)
        {
            report.Fail("fatal", "WPF failed to initialize or run", ex.ToString());
            report.Finish("FATAL");
            return 3;
        }
    }

    /// <summary>
    /// Real-API runs against a throwaway self-signed server certificate need that certificate in the (isolated) Wine prefix's trust store.
    /// This is a TEST-HARNESS-ONLY step: it never runs in the product, requires an explicit environment opt-in, and the application's TLS
    /// validation is untouched. On a real Windows machine adding to the root store would raise a security prompt, so do not enable it there.
    /// </summary>
    private static void TrustTestCertificate(SmokeOptions options)
    {
        if (!options.Real || options.TrustCert is not { Length: > 0 } path || Environment.GetEnvironmentVariable("GOLDTECH_SMOKE_ALLOW_TRUST_IMPORT") != "1")
        {
            return;
        }

        using var store = new System.Security.Cryptography.X509Certificates.X509Store(
            System.Security.Cryptography.X509Certificates.StoreName.Root, System.Security.Cryptography.X509Certificates.StoreLocation.CurrentUser);
        store.Open(System.Security.Cryptography.X509Certificates.OpenFlags.ReadWrite);
        store.Add(System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadCertificateFromFile(path));
    }
}
