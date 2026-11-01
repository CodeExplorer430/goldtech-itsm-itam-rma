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
}
