using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Nothing started by one user may reach the next one. Demo adapters, no network.
[Trait("Kind", "Mock")]
public class SessionSafetyTests
{
    private readonly DemoTicketApi _demo = new();
    private readonly GatedTicketApi _api;
    private readonly SessionState _session = TestSupport.SignedInTechnician();
    private readonly TicketDetailViewModel _detail;

    public SessionSafetyTests()
    {
        _api = new GatedTicketApi(_demo);
        _detail = new TicketDetailViewModel(_api, _session);
    }

    [Fact]
    public async Task Clear_cancels_the_load_in_flight_and_its_late_ticket_is_not_applied()
    {
        var held = _api.HeldDetail = new TaskCompletionSource<ApiResult<TicketDetail>>();
        var load = _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);

        _detail.Clear(); // sign-out or another user signs in
        Assert.True(_api.DetailTokens.Single().IsCancellationRequested);
        Assert.False(_detail.IsLoading);

        held.SetResult(await _demo.GetDetailAsync(DemoTicketApi.InProgressTicketId, TestContext.Current.CancellationToken));
        await load;

        Assert.False(_detail.HasTicket);
        Assert.Null(_detail.ErrorMessage);
    }

    [Fact]
    public async Task A_late_401_from_a_load_does_not_expire_the_next_users_session()
    {
        var held = _api.HeldDetail = new TaskCompletionSource<ApiResult<TicketDetail>>();
        var load = _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);

        _detail.Clear();
        held.SetResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Unauthorized)));
        await load;

        Assert.False(_session.IsExpired);
        Assert.Null(_detail.ErrorMessage);
    }

    [Fact]
    public async Task Clear_cancels_a_reload_in_flight()
    {
        await _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        var held = _api.HeldDetail = new TaskCompletionSource<ApiResult<TicketDetail>>();
        var reload = _detail.ReloadLatestCommand.ExecuteAsync(null);

        _detail.Clear();

        Assert.True(_api.DetailTokens[^1].IsCancellationRequested);
        held.SetResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Unauthorized)));
        await reload;
        Assert.False(_session.IsExpired);
    }

    [Fact]
    public async Task A_late_write_success_leaves_the_next_users_input_alone_and_reads_nothing()
    {
        await _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        _detail.NewWorkLog = "first user's note";
        var gate = new TaskCompletionSource();
        _demo.Gate = gate.Task;
        var write = _detail.AddWorkLogCommand.ExecuteAsync(null);

        _detail.Clear();
        await _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        _detail.NewWorkLog = "second user's note";
        var reads = _api.DetailTokens.Count;
        gate.SetResult();
        await write;

        Assert.Equal("second user's note", _detail.NewWorkLog);
        Assert.Equal(reads, _api.DetailTokens.Count);
        Assert.Null(_detail.ErrorMessage);
    }

    [Fact]
    public async Task A_late_refresh_failure_after_a_write_does_not_prefix_the_next_users_message()
    {
        await _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        _detail.NewWorkLog = "first user's note";
        var held = _api.HeldDetail = new TaskCompletionSource<ApiResult<TicketDetail>>();
        var write = _detail.AddWorkLogCommand.ExecuteAsync(null); // saved; the follow-up read is still pending

        _detail.Clear();
        _demo.NextError = new ApiError(ApiErrorKind.Network);
        await _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        var own = _detail.ErrorMessage;
        held.SetResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Server)));
        await write;

        Assert.Equal(own, _detail.ErrorMessage);
    }
}
