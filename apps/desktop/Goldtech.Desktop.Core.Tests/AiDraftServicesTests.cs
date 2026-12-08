using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;

namespace Goldtech.Desktop.Core.Tests;

// The factory the composition root calls. The real branch never exposes the demo adapter.
[Trait("Kind", "Mock")]
public class AiDraftServicesTests
{
    private static readonly AiDraftRequest Request = new(AiDraftTask.RefineWorklog, AiDraftTestSupport.RecordId, "Reseated the cable; not yet tested", null, 3);

    [Fact]
    public void Real_composition_with_an_http_client_is_available_and_uses_the_http_adapter()
    {
        using var http = new HttpClient(new StubHandler(_ => StubHandler.Json("{}"))) { BaseAddress = new Uri("https://api.test/") };

        var services = AiDraftServices.Create(demo: false, http);

        Assert.Equal(CapabilityState.Available, services.Capability.State);
        Assert.True(services.Capability.IsUsable);
        Assert.IsType<HttpAiDraftApi>(services.Api);
        Assert.IsNotType<DemoAiDraftApi>(services.Api);
    }

    [Fact]
    public async Task Real_composition_without_an_http_client_is_unavailable_and_never_demo()
    {
        var services = AiDraftServices.Create(demo: false, http: null);

        Assert.Equal(CapabilityState.Unavailable, services.Capability.State);
        Assert.Equal("API client not configured", services.Capability.Reason);
        Assert.IsNotType<DemoAiDraftApi>(services.Api);
        var result = await services.Api.DraftAsync(Request, TestContext.Current.CancellationToken);
        Assert.False(result.IsSuccess); // a direct call is refused, never answered with demo text
        Assert.Null(result.Value);
    }

    [Fact]
    public void Demo_composition_is_labelled_demo_and_uses_the_demo_adapter()
    {
        var services = AiDraftServices.Create(demo: true, http: null);

        Assert.Equal(CapabilityState.Demo, services.Capability.State);
        Assert.Contains("not an AI model", services.Capability.Reason, StringComparison.Ordinal);
        Assert.IsType<DemoAiDraftApi>(services.Api);
    }

    [Fact]
    public void An_unconfigured_workspace_has_no_usable_ai()
    {
        Assert.False(AiDraftServices.None.Capability.IsUsable);
        Assert.IsNotType<DemoAiDraftApi>(AiDraftServices.None.Api);
    }

    [Fact]
    public async Task The_demo_adapter_echoes_what_it_was_given_like_the_real_endpoint()
    {
        var result = await new DemoAiDraftApi().DraftAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(Request.SourceText, result.Value!.SourceText);
        Assert.Equal(3, result.Value.SourceVersion);
    }
}
