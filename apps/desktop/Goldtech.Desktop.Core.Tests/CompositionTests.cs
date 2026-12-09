using System.Reflection;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Composition;
using Goldtech.Desktop.Core.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Regression guard: synthetic data only on explicit opt-in, never as a fallback.</summary>
[Trait("Kind", "Mock")]
public class CompositionTests
{
    private static string? NoEnv(string _) => null;

    [Fact]
    public void Default_composition_uses_real_http_adapters_and_no_demo_banner()
    {
        using var build = WorkbenchServices.Build([], NoEnv);

        Assert.False(build.IsDemo);
        Assert.IsType<HttpTicketApi>(build.Services!.GetRequiredService<ITicketApi>());
        Assert.IsType<HttpAuthApi>(build.Services!.GetRequiredService<IAuthApi>());
        Assert.Equal(string.Empty, build.Shell.DataSourceNotice);
        Assert.Equal("localhost:7443", build.Shell.ServerLabel);
    }

    [Fact]
    public void Real_http_handler_follows_no_redirects_keeps_no_cookies_and_validates_certificates_normally()
    {
        using var build = WorkbenchServices.Build([], NoEnv);
        var client = build.Services!.GetRequiredService<HttpClient>();

        // HttpClient does not expose its handler; read the one actually in use rather than trusting a registration.
        var outer = typeof(HttpMessageInvoker).GetField("_handler", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client);
        var activity = Assert.IsType<ActivityHandler>(Assert.IsType<BearerHandler>(outer).InnerHandler);
        var sockets = Assert.IsType<SocketsHttpHandler>(activity.InnerHandler);

        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseCookies);
        Assert.Null(sockets.SslOptions.RemoteCertificateValidationCallback);
    }

    [Fact]
    public void Demo_flag_selects_demo_adapters_with_visible_notice()
    {
        using var build = WorkbenchServices.Build(["--DEMO"], NoEnv);

        Assert.True(build.IsDemo);
        Assert.IsType<DemoTicketApi>(build.Services!.GetRequiredService<ITicketApi>());
        Assert.IsType<DemoAuthApi>(build.Services!.GetRequiredService<IAuthApi>());
        Assert.StartsWith("DEMO MODE", build.Shell.DataSourceNotice);
    }

    [Theory]
    [InlineData("http://api.example.test/")]
    [InlineData("ftp://x/")]
    [InlineData("not a url")]
    public void Invalid_api_address_fails_to_start_instead_of_falling_back_to_demo(string address)
    {
        using var build = WorkbenchServices.Build([], name => name == ApiOptions.EnvironmentVariable ? address : null);

        Assert.Null(build.Services);
        Assert.False(build.IsDemo);
        Assert.NotNull(build.Problem);
    }

    [Fact]
    public async Task Unreachable_api_shows_an_error_and_never_demo_rows()
    {
        using var build = WorkbenchServices.Build([], name => name == ApiOptions.EnvironmentVariable ? "http://127.0.0.1:1/" : null);
        var shell = build.Shell;
        shell.Login.Username = "technician.demo";

        await shell.Login.SignInCommand.ExecuteAsync("anything");
        await shell.Queue.RefreshCommand.ExecuteAsync(null);

        Assert.False(build.Services!.GetRequiredService<SessionState>().IsSignedIn);
        Assert.Contains("cannot be reached", shell.Login.ErrorMessage);
        Assert.Empty(shell.Queue.Tickets);
    }
}
