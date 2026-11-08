using System.Net;
using Goldtech.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Goldtech.Api.Tests;

public class ProxyTests
{
    [Theory]
    [InlineData("192.0.2.2", "staging.example", "https", "staging.example")]
    [InlineData("192.0.2.3", "staging.example", "http", "api:8080")]
    [InlineData("127.0.0.1", "staging.example", "http", "api:8080")]
    [InlineData("192.0.2.2", "evil.example", "https", "api:8080")]
    public async Task OnlyExactProxyAndAllowedHostAreForwarded(string peer, string host, string scheme, string expectedHost)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingProxy:Address"] = "192.0.2.2",
            ["StagingProxy:Host"] = "staging.example"
        }).Build();
        var options = StagingProxy.CreateOptions(config);
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Scheme = "http"; context.Request.Host = new HostString("api:8080");
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-Host"] = host;
        using var logger = LoggerFactory.Create(_ => { });
        await new ForwardedHeadersMiddleware(_ => Task.CompletedTask, logger, Options.Create(options)).Invoke(context);
        Assert.Equal(scheme, context.Request.Scheme);
        Assert.Equal(expectedHost, context.Request.Host.Value);
    }
    [Fact]
    public void PortIsExcludedFromFrameworkHostAllowlist()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingProxy:Address"] = "192.0.2.2",
            ["StagingProxy:Host"] = "localhost:3000"
        }).Build();
        Assert.Equal(new[] { "localhost" }, StagingProxy.CreateOptions(config).AllowedHosts);
    }
    [Theory]
    [InlineData("", "staging.example")]
    [InlineData("192.0.2.2", "*")]
    [InlineData("192.0.2.2", "https://staging.example")]
    public void InvalidTrustConfigurationFailsClosed(string address, string host)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["StagingProxy:Address"] = address,
            ["StagingProxy:Host"] = host
        }).Build();
        Assert.Throws<InvalidOperationException>(() => StagingProxy.CreateOptions(config));
    }
}
