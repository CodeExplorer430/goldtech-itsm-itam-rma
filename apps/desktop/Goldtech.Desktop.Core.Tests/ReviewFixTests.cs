using System.Net;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Regression tests for the independent review of the integrated head: unsaved input survives ticket switching, late results of
// a cleared workspace are ignored, a 401 from the AI route expires the session, and only a plain token is shown as a reference.
[Trait("Kind", "Mock")]
public class ReviewFixTests
{
    private readonly DemoTicketApi _tickets = new();
    private readonly DemoAuthApi _auth = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private ShellViewModel Shell() =>
        new(new WorkQueueViewModel(_tickets, _session), new TicketDetailViewModel(_tickets, _session), new LoginViewModel(_auth, _session), _session, _auth, string.Empty, "t");

    [Fact]
    public async Task Opening_another_ticket_keeps_unsaved_input_and_says_why_until_it_is_cleared()
    {
        var shell = Shell();
        await shell.Queue.RefreshCommand.ExecuteAsync(null);
        var first = shell.Queue.Tickets.First(t => t.Id == DemoTicketApi.InProgressTicketId);
        var other = shell.Queue.Tickets.First(t => t.Id != first.Id);
        shell.Queue.SelectedTicket = first;
        await WaitAsync(() => shell.Detail.HasTicket);
        shell.Detail.NewWorkLog = "Typed but not yet saved";

        shell.Queue.SelectedTicket = other;

        Assert.Equal(first.Id, shell.Detail.Current!.Id);
        Assert.Equal(first.Id, shell.Queue.SelectedTicket!.Id);
        Assert.Equal("Typed but not yet saved", shell.Detail.NewWorkLog);
        Assert.Contains("unsaved input", shell.Queue.ErrorMessage);

        shell.Detail.NewWorkLog = string.Empty;
        shell.Queue.SelectedTicket = other;
        await WaitAsync(() => shell.Detail.Current?.Id == other.Id);

        Assert.Equal(other.Id, shell.Detail.Current!.Id);
        Assert.Null(shell.Queue.ErrorMessage);
    }

    [Fact]
    public async Task A_result_that_arrives_after_the_workspace_was_cleared_is_ignored()
    {
        var gate = new TaskCompletionSource();
        var detail = new TicketDetailViewModel(_tickets, _session);
        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = "Note in flight";
        _tickets.Gate = gate.Task;
        _tickets.NextError = new ApiError(ApiErrorKind.StaleVersion, Code: "stale_version");
        var write = detail.AddWorkLogCommand.ExecuteAsync(null);
        await WaitAsync(() => detail.IsBusy);

        detail.Clear(); // sign-out or a different ticket
        gate.SetResult();
        await write;

        Assert.False(detail.IsBusy);
        Assert.Null(detail.ErrorMessage);
        Assert.False(detail.HasConflict);
    }

    [Fact]
    public async Task A_401_from_the_ai_route_reports_the_session_as_expired_without_retrying()
    {
        var api = new ScriptedAiDraftApi();
        var detail = new TicketDetailViewModel(_tickets, _session, new AiDraftServices(api, ModuleCapability.Available()));
        await detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        detail.NewWorkLog = "replaced toner, not yet tested";
        detail.OpenAiEditorCommand.Execute(null);
        var run = detail.AiEditor!.RequestSuggestionCommand.ExecuteAsync(null);
        await WaitAsync(() => api.Pending.Count == 1);

        api.Pending[0].SetResult(ApiResult<AiDraftResult>.Fail(new ApiError(ApiErrorKind.Unauthorized, Code: "http_401")));
        await run;

        Assert.True(_session.IsExpired);
        Assert.Single(api.Requests);
    }

    [Theory]
    [InlineData("0HNPQQCQIQBJG:00000001", "0HNPQQCQIQBJG:00000001")]
    [InlineData("<b>Click here</b>", null)]
    [InlineData("a b", null)]
    [InlineData("x1234567890x1234567890x1234567890x1234567890x1234567890x1234567890", null)]
    public async Task Only_a_short_plain_correlation_token_is_ever_shown(string header, string? shown)
    {
        var handler = new StubHandler(_ =>
        {
            var response = StubHandler.Json("{}", HttpStatusCode.InternalServerError);
            response.Headers.TryAddWithoutValidation("X-Correlation-ID", header);
            return response;
        });
        var api = new HttpTicketApi(StubHandler.Client(handler));

        var result = await api.ListAsync(null, 10, TestContext.Current.CancellationToken);

        Assert.Equal(shown, result.Error!.CorrelationId);
        Assert.DoesNotContain("Click here", result.Error.UserMessage);
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.True(condition());
    }
}
