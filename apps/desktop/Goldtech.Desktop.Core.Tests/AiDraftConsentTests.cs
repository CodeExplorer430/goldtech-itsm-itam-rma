using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Tests;

// SPEC-005 FR-014..016: say where the text would go before sending it, ask once per request when it may leave, and be honest
// when AI is off. MOCK: the server's own enforcement is tested in the API project.
[Trait("Kind", "Mock")]
public class AiDraftConsentTests
{
    private const string Note = "Reseated the cable; not yet tested";
    private readonly SaveRecorder _save = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AiDraftEditorViewModel Open(ScriptedAiDraftApi api) => AiDraftTestSupport.Editor(api, _save, Note, Capabilities.ModuleCapability.Available());

    private static Task<ApiResult<AiProcessing>> Failed => Task.FromResult(ApiResult<AiProcessing>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "http_404")));

    [Theory]
    [InlineData("external")]
    [InlineData("failed")]
    [InlineData("unanswered")]
    [InlineData("local_but_consent_required")]
    [InlineData("external_without_consent_flag")]
    public async Task Anything_but_a_clear_local_answer_needs_an_unticked_consent_before_a_request(string answer)
    {
        var api = new ScriptedAiDraftApi
        {
            Processing = answer switch
            {
                "external" => ScriptedAiDraftApi.Answer(external: true),
                "failed" => Failed,
                "unanswered" => new TaskCompletionSource<ApiResult<AiProcessing>>().Task,
                "local_but_consent_required" => ScriptedAiDraftApi.Answer(external: false, consentRequired: true),
                _ => ScriptedAiDraftApi.Answer(external: true, consentRequired: false),
            },
        };

        var vm = Open(api);

        Assert.True(vm.NeedsConsent);
        Assert.False(vm.ExternalConsent);
        Assert.Contains("external", vm.DestinationNotice, StringComparison.Ordinal);
        Assert.False(vm.RequestSuggestionCommand.CanExecute(null));
        await vm.RequestSuggestionCommand.ExecuteAsync(null); // a direct invocation must not bypass the box either
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task Consent_is_sent_with_one_request_and_cleared_for_the_next()
    {
        var api = new ScriptedAiDraftApi { Processing = ScriptedAiDraftApi.Answer(external: true) };
        var vm = Open(api);

        vm.ExternalConsent = true;
        Assert.True(vm.RequestSuggestionCommand.CanExecute(null));
        var run = vm.RequestSuggestionCommand.ExecuteAsync(null);

        Assert.True(Assert.Single(api.Requests).ExternalProcessingConsent);
        Assert.False(vm.ExternalConsent);
        api.Pending[0].SetResult(ScriptedAiDraftApi.Suggest("Reseated the cable; not yet tested."));
        await run;
        Assert.Equal(Note, vm.OriginalText);
        Assert.False(vm.RequestSuggestionCommand.CanExecute(null));
        Assert.Empty(_save.Saved);
    }

    [Fact]
    public async Task The_consent_box_is_disabled_while_a_request_runs()
    {
        var api = new ScriptedAiDraftApi { Processing = ScriptedAiDraftApi.Answer(external: true) };
        var vm = Open(api);
        Assert.True(vm.CanGiveConsent);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.ExternalConsent = true;

        var run = vm.RequestSuggestionCommand.ExecuteAsync(null);

        Assert.False(vm.CanGiveConsent);
        Assert.Contains(nameof(vm.CanGiveConsent), changed);
        api.Pending[0].SetResult(ScriptedAiDraftApi.Suggest("Done."));
        await run;
        Assert.True(vm.CanGiveConsent);
        var box = XDocument.Load(ViewPath()).Descendants().Single(e => (string?)e.Attribute("IsChecked") == "{Binding ExternalConsent}");
        Assert.Equal("{Binding CanGiveConsent}", (string?)box.Attribute("IsEnabled"));
    }

    [Fact]
    public async Task Local_processing_is_named_and_needs_no_consent()
    {
        var api = new ScriptedAiDraftApi();
        var vm = Open(api);

        Assert.False(vm.NeedsConsent);
        Assert.Contains("not sent to an external", vm.DestinationNotice, StringComparison.Ordinal);
        var run = vm.RequestSuggestionCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(api.Requests).ExternalProcessingConsent);
        api.Pending[0].SetResult(ScriptedAiDraftApi.Suggest("Done."));
        await run;
    }

    [Fact]
    public async Task The_screen_updates_when_the_answer_arrives_late()
    {
        var answer = new TaskCompletionSource<ApiResult<AiProcessing>>();
        var vm = Open(new ScriptedAiDraftApi { Processing = answer.Task });
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        answer.SetResult(ApiResult<AiProcessing>.Ok(new AiProcessing(true, false, false)));
        await vm.ProcessingCheck;

        Assert.False(vm.NeedsConsent);
        Assert.True(vm.RequestSuggestionCommand.CanExecute(null));
        Assert.Contains(nameof(vm.NeedsConsent), changed);
        Assert.Contains(nameof(vm.DestinationNotice), changed);
    }

    [Fact]
    public async Task Server_side_disabled_is_said_plainly_and_manual_saving_still_works()
    {
        var api = new ScriptedAiDraftApi { Processing = ScriptedAiDraftApi.Answer(external: false, enabled: false) };
        var vm = Open(api);

        Assert.False(vm.IsAiAvailable);
        Assert.False(vm.NeedsConsent);
        Assert.Null(vm.DestinationNotice);
        Assert.Contains("turned off", vm.UnavailableReason, StringComparison.Ordinal);
        Assert.False(vm.RequestSuggestionCommand.CanExecute(null));
        vm.FactsConfirmed = true;
        await vm.AcceptCommand.ExecuteAsync(null);
        Assert.Equal([Note], _save.Saved);
        Assert.Null(Assert.Single(_save.Origins));
    }

    [Fact]
    public async Task A_server_demand_for_consent_asks_the_user_and_never_retries()
    {
        var api = new ScriptedAiDraftApi(); // the answer said local, then the operator changed the provider
        var vm = Open(api);
        var run = vm.RequestSuggestionCommand.ExecuteAsync(null);

        api.Pending[0].SetResult(ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Forbidden, Code: "ai_consent_required")));
        await run;

        Assert.Single(api.Requests);
        Assert.True(vm.NeedsConsent);
        Assert.False(vm.ExternalConsent);
        Assert.Contains("consent", vm.AiMessage, StringComparison.Ordinal);
        Assert.Contains(AiDraftMessages.ManualStillWorks, vm.AiMessage, StringComparison.Ordinal);
        Assert.Equal(Note, vm.WorkingText);
    }

    [Fact]
    public void The_view_shows_the_destination_and_a_named_consent_box_that_starts_unbound_to_true()
    {
        var view = XDocument.Load(ViewPath()).Descendants().ToList();

        Assert.Contains(view, e => (string?)e.Attribute("Text") == "{Binding DestinationNotice}");
        var box = Assert.Single(view, e => e.Name.LocalName == "CheckBox" && (string?)e.Attribute("IsChecked") == "{Binding ExternalConsent}");
        Assert.False(string.IsNullOrWhiteSpace((string?)box.Attribute("AutomationProperties.Name")));
        Assert.Contains("NeedsConsent", (string?)box.Attribute("Visibility"), StringComparison.Ordinal);
    }

    private static string ViewPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "Goldtech.Desktop", "Views", "AiDraft", "AiDraftEditorView.xaml");
            if (File.Exists(file))
            {
                return file;
            }
        }

        throw new InvalidOperationException("AI editor view not found next to the test assembly.");
    }

    private static (HttpAiDraftApi Api, ContractStubHandler Handler) Http(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        var handler = new ContractStubHandler(_ => StubHandler.Json(json, status));
        return (new HttpAiDraftApi(ContractStubHandler.Client(handler)), handler);
    }

    [Fact]
    public async Task The_adapter_reads_the_capability_from_the_contract_route()
    {
        var (api, handler) = Http("""{"enabled":true,"external":true,"qualified":false,"consentRequired":true}""");

        var result = await api.GetCapabilityAsync(Ct);

        Assert.Equal(new AiProcessing(true, true, true), result.Value);
        var seen = Assert.Single(handler.Requests);
        Assert.Equal((HttpMethod.Get, "/api/v1/ai/capabilities"), (seen.Method, seen.PathAndQuery));
        Assert.Empty(handler.Violations);
    }

    [Theory]
    [InlineData("""{"enabled":true,"qualified":false,"consentRequired":false}""", HttpStatusCode.OK)]
    [InlineData("""{"enabled":true,"external":false,"qualified":false}""", HttpStatusCode.OK)]
    [InlineData("""{"enabled":true,"external":null,"qualified":false,"consentRequired":false}""", HttpStatusCode.OK)]
    [InlineData("null", HttpStatusCode.OK)]
    [InlineData("<html>", HttpStatusCode.OK)]
    [InlineData("{}", HttpStatusCode.NotFound)]
    public async Task An_incomplete_or_failed_capability_answer_is_unknown_never_local(string body, HttpStatusCode status)
    {
        var (api, _) = Http(body, status);

        var result = await api.GetCapabilityAsync(Ct);

        Assert.False(result.IsSuccess);
        Assert.NotEqual("stub", result.Error!.Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_consent_field_is_on_the_wire_only_when_given(bool consent)
    {
        var (api, handler) = Http("""{"status":"suggested","suggestion":"x","warnings":[],"requiresUserReview":true,"sourceText":"x","sourceVersion":1}""");

        await api.DraftAsync(new AiDraftRequest(AiDraftTask.RefineWorklog, AiDraftTestSupport.RecordId, Note, "en", 1, consent), Ct);

        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.Equal(consent, body.RootElement.TryGetProperty("externalProcessingConsent", out var sent) && sent.GetBoolean());
        Assert.Equal(consent, body.RootElement.TryGetProperty("externalProcessingConsent", out _));
        Assert.Empty(handler.Violations);
    }

    [Fact]
    public async Task The_demo_says_the_text_stays_on_this_computer()
    {
        var vm = AiDraftTestSupport.Editor(new DemoAiDraftApi(), _save, Note);
        await vm.ProcessingCheck;

        Assert.False(vm.NeedsConsent);
        Assert.Contains("stays on this computer", vm.DestinationNotice, StringComparison.Ordinal);
    }
}
