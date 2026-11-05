using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Goldtech.Desktop.SmokeTests;

public sealed record CheckResult(string Id, string Name, string Status, string Detail);

public sealed record SmokeOptions(string OutDir, TimeSpan Timeout, double? ExpectedScale, bool Real = false, string? TrustCert = null)
{
    public static SmokeOptions Parse(string[] args)
    {
        var outDir = "smoke-results";
        var timeout = TimeSpan.FromSeconds(90);
        double? scale = null;
        string? trust = null;
        var real = args.Contains("--real");
        for (var i = 0; i < args.Length - 1; i++)
        {
            switch (args[i])
            {
                case "--out":
                    outDir = args[i + 1];
                    break;
                case "--timeout-seconds" when int.TryParse(args[i + 1], out var seconds):
                    timeout = TimeSpan.FromSeconds(seconds);
                    break;
                case "--trust-cert":
                    trust = args[i + 1];
                    break;
                case "--expect-scale" when double.TryParse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture, out var s):
                    scale = s;
                    break;
            }
        }

        return new SmokeOptions(Path.GetFullPath(outDir), timeout, scale, real, trust);
    }
}

/// <summary>Incrementally persisted result: the file always shows the last phase reached, even if the process dies.</summary>
public sealed class SmokeReport(SmokeOptions options)
{
    private readonly object _gate = new();
    private readonly List<CheckResult> _checks = [];
    private readonly Dictionary<string, string> _environment = [];
    private string _outcome = "RUNNING";
    private string _lastPhase = "start";

    public int ExitCode => _outcome switch { "PASS" => 0, "FAIL" => 2, "TIMEOUT" => 4, _ => 3 };

    public bool HasFailures
    {
        get
        {
            lock (_gate)
            {
                return _checks.Any(c => c.Status == "FAIL");
            }
        }
    }

    public void RecordRuntime()
    {
        lock (_gate)
        {
            _environment["os"] = RuntimeInformation.OSDescription;
            _environment["framework"] = RuntimeInformation.FrameworkDescription;
            _environment["processArchitecture"] = RuntimeInformation.ProcessArchitecture.ToString();
            _environment["runtimeIdentifier"] = RuntimeInformation.RuntimeIdentifier;
            _environment["clr"] = Environment.Version.ToString();
            _environment["wineHostHint"] = Environment.GetEnvironmentVariable("WINELOADERNOEXEC") is null ? "unknown" : "wine";
        }

        Add("P0.runtime", "Runtime starts and reports its environment (no WPF touched yet)", "PASS", $"{RuntimeInformation.FrameworkDescription} on {RuntimeInformation.OSDescription}");
    }

    public void Pass(string id, string name, string detail = "") => Add(id, name, "PASS", detail);

    public void Fail(string id, string name, string detail) => Add(id, name, "FAIL", detail);

    public void Info(string id, string name, string detail) => Add(id, name, "INFO", detail);

    public void Finish(string outcome)
    {
        lock (_gate)
        {
            _outcome = outcome;
            Write();
        }
    }

    private void Add(string id, string name, string status, string detail)
    {
        lock (_gate)
        {
            _checks.Add(new CheckResult(id, name, status, detail));
            _lastPhase = id;
            Write();
        }

        Console.WriteLine($"[{status}] {id} {name}{(detail.Length > 0 ? " :: " + detail : string.Empty)}");
    }

    private void Write()
    {
        Directory.CreateDirectory(options.OutDir);
        var json = JsonSerializer.Serialize(
            new { tool = "Goldtech.Desktop.SmokeTests", outcome = _outcome, lastPhase = _lastPhase, environment = _environment, checks = _checks },
            new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        File.WriteAllText(Path.Combine(options.OutDir, "result.json"), json);
    }
}
