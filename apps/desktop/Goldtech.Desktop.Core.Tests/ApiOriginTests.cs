using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Composition;

namespace Goldtech.Desktop.Core.Tests;

// The address decides where passwords go, so a setting may only pick this computer or a server approved when the app was built.
[Trait("Kind", "Mock")]
public sealed class ApiOriginTests : IDisposable
{
    private const string Approved = "https://staging.example.test; https://api.example.test:8443/";

    private readonly string _folder = Directory.CreateTempSubdirectory("goldtech-origins-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private WorkbenchBuild Build(string? environment, string? file = null, string? approved = Approved)
    {
        if (file is not null)
        {
            File.WriteAllText(Path.Combine(_folder, ApiOptions.SettingsFile), $$"""{ "apiBaseUrl": "{{file}}" }""");
        }

        return WorkbenchServices.Build([], name => name == ApiOptions.EnvironmentVariable ? environment : null, _folder, approved);
    }

    [Theory]
    [InlineData("https://staging.example.test/", "staging.example.test")]
    [InlineData("HTTPS://Staging.Example.Test:443", "staging.example.test")]
    [InlineData("https://api.example.test:8443/", "api.example.test:8443")]
    [InlineData("https://localhost:9999/", "localhost:9999")]
    [InlineData("http://127.0.0.1:5000/", "127.0.0.1:5000")]
    [InlineData("https://[::1]:7443/", "[::1]:7443")]
    public void An_approved_server_or_this_computer_is_accepted(string address, string label)
    {
        using var build = Build(address);

        Assert.Null(build.Problem);
        Assert.Equal(label, build.Shell.ServerLabel);
    }

    [Theory]
    [InlineData("https://evil.example.test/")]
    [InlineData("https://staging.example.test.evil.test/")]
    [InlineData("https://sub.staging.example.test/")]
    [InlineData("https://staging.example.test:8443/")]
    [InlineData("https://api.example.test/")]
    [InlineData("https://localhost.evil.test/")]
    public void Another_host_or_port_is_refused_and_the_message_says_the_build_does_not_allow_it(string address)
    {
        foreach (var (environment, file) in new[] { (address, (string?)null), ((string?)null, address) })
        {
            using var build = Build(environment, file);

            Assert.Null(build.Services);
            Assert.Contains("This build does not allow that server", build.Problem);
        }
    }

    [Theory]
    [InlineData("http://staging.example.test/")]
    [InlineData("https://staging.example.test/api")]
    [InlineData("https://staging.example.test/#part")]
    [InlineData("https://staging.example.test/?token=x")]
    [InlineData("https://user:pw@staging.example.test/")]
    [InlineData("https://localhost:7443/api/")]
    public void Plain_http_to_another_machine_and_anything_but_an_origin_are_refused(string address)
    {
        using var build = Build(address, approved: Approved + ";http://staging.example.test");

        Assert.Null(build.Services);
        Assert.NotNull(build.Problem);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("staging.example.test;https://staging.example.test/api;http://staging.example.test")]
    public void Without_a_valid_entry_only_this_computer_is_allowed(string? approved)
    {
        using var refused = Build("https://staging.example.test/", approved: approved);
        using var local = Build(null, approved: approved);

        Assert.Null(refused.Services);
        Assert.Equal("localhost:7443", local.Shell.ServerLabel);
    }

    [Fact]
    public void The_environment_variable_wins_even_when_it_is_the_one_refused()
    {
        using var refused = Build("https://evil.example.test/", "https://staging.example.test/");
        using var accepted = Build("https://staging.example.test/", "https://evil.example.test/");

        Assert.Null(refused.Services);
        Assert.Equal("staging.example.test", accepted.Shell.ServerLabel);
    }
}
