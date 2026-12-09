using System.Net;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Rma;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// A late 401 belongs to the session that sent the request, and "session expired" messages end with the new sign-in.
[Trait("Kind", "Mock")]
public class SessionRecoveryTests
{
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private void SignInAgain() =>
        _session.SignIn(new LoginResult("new-token", DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));

    /// <summary>The real bearer handler over a server whose next answer (a 401) is held back.</summary>
    private (HttpClient Http, TaskCompletionSource Release) HeldUnauthorized()
    {
        var release = new TaskCompletionSource();
        var http = new HttpClient(new BearerHandler(_session, new Uri("https://api.test/")) { InnerHandler = new LateUnauthorized(release.Task) })
        {
            BaseAddress = new Uri("https://api.test/"),
        };
        return (http, release);
    }

    private static Task SendAsync(string screen, HttpClient http, SessionState session) => screen switch
    {
        "queue" => new WorkQueueViewModel(new HttpTicketApi(http), session).RefreshCommand.ExecuteAsync(null),
        "ticket" => new TicketDetailViewModel(new HttpTicketApi(http), session).LoadCommand.ExecuteAsync(Guid.NewGuid()),
        "asset" => new AssetRepairViewModel(new HttpAssetRepairApi(http), session).LoadAssetsCommand.ExecuteAsync(null),
        "rma-list" => new RmaWorkbenchViewModel(new HttpRmaAssessmentApi(http), false, session).RefreshCommand.ExecuteAsync(null),
        _ => new RmaAssessmentViewModel(new HttpRmaAssessmentApi(http), session).LoadCommand.ExecuteAsync(Guid.NewGuid()),
    };

    [Theory]
    [InlineData("queue")]
    [InlineData("ticket")]
    [InlineData("asset")]
    [InlineData("rma-list")]
    [InlineData("rma-case")]
    public async Task A_401_for_an_earlier_sessions_token_does_not_expire_the_new_session(string screen)
    {
        var (http, release) = HeldUnauthorized();
        var pending = SendAsync(screen, http, _session);
        _session.ReportExpired();
        SignInAgain();

        release.SetResult();
        await pending;

        Assert.False(_session.IsExpired);
        Assert.True(_session.IsSignedIn);
    }

    [Theory]
    [InlineData("queue")]
    [InlineData("ticket")]
    [InlineData("asset")]
    [InlineData("rma-list")]
    [InlineData("rma-case")]
    public async Task A_401_for_the_current_token_still_expires_the_session(string screen)
    {
        var (http, release) = HeldUnauthorized();
        release.SetResult();

        await SendAsync(screen, http, _session);

        Assert.True(_session.IsExpired);
    }

    [Fact]
    public async Task A_401_arriving_after_sign_out_does_not_announce_an_expired_session()
    {
        var (http, release) = HeldUnauthorized();
        var pending = SendAsync("rma-list", http, _session);
        _session.SignOut();

        release.SetResult();
        await pending;

        Assert.False(_session.IsExpired);
    }

    [Fact]
    public async Task The_ticket_message_goes_after_the_new_sign_in_and_the_typed_text_stays()
    {
        var demo = new DemoTicketApi();
        var detail = new TicketDetailViewModel(demo, _session);
        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = "typed note";
        demo.NextError = new ApiError(ApiErrorKind.Unauthorized, "ref-1");
        await detail.AddWorkLogCommand.ExecuteAsync(null);
        Assert.Contains("session has expired", detail.ErrorMessage);

        SignInAgain();

        Assert.Null(detail.ErrorMessage);
        Assert.Equal("typed note", detail.NewWorkLog);
    }

    [Fact]
    public async Task The_ai_editors_session_messages_go_after_the_new_sign_in()
    {
        var demo = new DemoTicketApi();
        var detail = new TicketDetailViewModel(demo, _session, AiDraftServices.Create(true, null));
        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = "replaced psu fan, not tested after boot";
        detail.OpenAiEditorCommand.Execute(null);
        var editor = detail.AiEditor!;
        editor.FactsConfirmed = true;
        _session.ReportExpired();
        await editor.AcceptCommand.ExecuteAsync(null);
        Assert.Contains("session has expired", editor.SaveErrorMessage);

        SignInAgain();

        Assert.Null(editor.SaveErrorMessage);
        Assert.Equal("replaced psu fan, not tested after boot", editor.WorkingText);
    }

    [Fact]
    public async Task The_asset_and_component_change_messages_go_after_the_new_sign_in_and_the_input_stays()
    {
        var demo = new DemoAssetRepairApi();
        var root = new AssetRepairViewModel(demo, _session) { ServiceTagQuery = DemoAssetRepairApi.LaptopTag };
        await root.LookUpCommand.ExecuteAsync(null);
        var form = root.Change!;
        form.InstalledCategory = "RAM";
        form.Slot = "DIMM2";
        demo.NextError = new ApiError(ApiErrorKind.Unauthorized);
        await form.SubmitCommand.ExecuteAsync(null);
        SignInAgain();
        demo.NextError = new ApiError(ApiErrorKind.Unauthorized);
        await root.RefreshAssetCommand.ExecuteAsync(null);
        Assert.Contains("session has expired", root.ErrorMessage);

        SignInAgain();

        Assert.Null(root.ErrorMessage);
        Assert.Null(form.ErrorMessage);
        Assert.Same(form, root.Change);
        Assert.Equal("RAM", form.InstalledCategory);
        Assert.Equal("DIMM2", form.Slot);
    }

    [Fact]
    public async Task The_rma_case_messages_go_after_the_new_sign_in_and_the_draft_stays()
    {
        var demo = new DemoRmaAssessmentApi();
        var vm = await RmaTestSupport.OpenAsync(demo, DemoRmaAssessmentApi.AssessingCaseId, _session);
        RmaTestSupport.FillDraft(vm);
        var draft = vm.BuildDraft();
        demo.NextError = new ApiError(ApiErrorKind.Unauthorized);
        await vm.SaveDraftCommand.ExecuteAsync(null);
        Assert.Contains("session has expired", vm.ErrorMessage);

        SignInAgain();

        Assert.Null(vm.ErrorMessage);
        Assert.Equal(draft, vm.BuildDraft());
    }

    [Theory]
    [InlineData(ApiErrorKind.Unauthorized)]
    [InlineData(ApiErrorKind.Network)]
    public async Task A_failed_rma_list_is_loaded_again_after_the_new_sign_in(ApiErrorKind kind)
    {
        var demo = new DemoRmaAssessmentApi();
        var workbench = new RmaWorkbenchViewModel(demo, isDemo: true, _session);
        demo.NextError = new ApiError(kind);
        await workbench.RefreshCommand.ExecuteAsync(null);
        Assert.Empty(workbench.Results);
        if (kind != ApiErrorKind.Unauthorized)
        {
            _session.ReportExpired();
        }

        Assert.False(workbench.NeedsInitialLoad); // nothing is requested behind the sign-in screen
        SignInAgain();

        Assert.True(workbench.NeedsInitialLoad); // the view loads whenever this turns true
        Assert.Null(workbench.ListMessage);
    }

    private sealed class LateUnauthorized(Task release) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await release; // ignores cancellation, like a reply already on the wire
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }
    }
}
