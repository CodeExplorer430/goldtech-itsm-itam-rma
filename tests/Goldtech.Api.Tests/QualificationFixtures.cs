using Goldtech.Api.Ai;
using Microsoft.Extensions.Configuration;

namespace Goldtech.Api.Tests;

// Builds live settings, valid signed records and temp record files. Records live in unique temp files because the binding caches by path.
public sealed class QualificationFixtures : IDisposable
{
    public const string OwnerUrl = "https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43#issuecomment-7543726298";
    public const string ModelVersion = "e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0e0";
    public static readonly string CorpusSha256 = QualificationBinding.QualificationCorpusSha256;
    private readonly List<string> files = [];

    private sealed class Env(string name) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = "";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
    public static Microsoft.Extensions.Hosting.IHostEnvironment Host(string name) => new Env(name);
    public static readonly Microsoft.Extensions.Hosting.IHostEnvironment Dev = Host("Development");

    // The record path override is honoured only in Development and Testing, so unit tests evaluate as Development.
    public static QualificationResult Evaluate(DraftProvider live, IConfiguration config, string environment = "Development") => QualificationBinding.Evaluate(live, config, environment);
    public static bool IsQualified(DraftProvider live, IConfiguration config, string environment = "Development") => QualificationBinding.IsQualified(live, config, environment);

    public static Dictionary<string, string?> Groq(params (string Key, string Value)[] changes) => With(new()
    {
        ["Ai:Provider"] = "groq",
        ["Ai:Model"] = "openai/gpt-oss-20b",
        ["Ai:EditPolicy"] = "bounded",
        ["Ai:AllowExternalSynthetic"] = "true",
        ["Ai:SyntheticDataOnly"] = "true",
        ["ASPNETCORE_ENVIRONMENT"] = "Staging",
        ["Ai:groq:ApiKey"] = "test-key-not-real"
    }, changes);

    public static Dictionary<string, string?> Local(params (string Key, string Value)[] changes) => With(new()
    {
        ["Ai:Provider"] = "ollama",
        ["Ai:Model"] = "synthetic-model:1b",
        ["Ai:EditPolicy"] = "bounded",
        ["Ai:ModelVersion"] = ModelVersion
    }, changes);

    private static Dictionary<string, string?> With(Dictionary<string, string?> settings, (string Key, string Value)[] changes)
    {
        foreach (var (key, value) in changes) settings[key] = value;
        return settings;
    }

    public static IConfiguration Config(Dictionary<string, string?> settings) => new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    public static DraftProvider Resolve(Dictionary<string, string?> settings) => DraftProvider.Resolve(Config(settings));

    public static QualificationRecord ValidFor(DraftProvider p) => QualificationBinding.Sign(new(1, "accepted", p.Name, p.Model, p.External ? "unavailable" : ModelVersion,
        QualificationBinding.PromptSha256(EditPolicy.Prompt(p.Policy)), QualificationBinding.OptionsSha256(p), QualificationBinding.QualificationCorpusVersion, CorpusSha256,
        EditPolicy.SafetyPolicyVersion(p.Policy), new string('d', 64),
        [new("Reviewer One", "factual_review", "2026-01-02"), new("Reviewer Two", "usefulness_review", "2026-01-03")], OwnerUrl, null));

    public string WriteText(string text)
    {
        var path = Path.Combine(Path.GetTempPath(), $"qualification-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, text);
        files.Add(path);
        return path;
    }

    public string Write(QualificationRecord record) => WriteText(record.ToJson());
    public string MissingPath() => Path.Combine(Path.GetTempPath(), $"qualification-{Guid.NewGuid():N}.missing");

    public static IConfiguration ConfigWithRecord(Dictionary<string, string?> settings, string path)
    {
        settings["Ai:QualificationRecordPath"] = path;
        return Config(settings);
    }

    public void Dispose() { foreach (var f in files) File.Delete(f); }
}
