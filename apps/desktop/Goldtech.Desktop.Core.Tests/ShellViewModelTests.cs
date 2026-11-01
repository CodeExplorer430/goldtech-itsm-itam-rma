using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

[Trait("Kind", "Mock")]
public class ShellViewModelTests
{
    [Fact]
    public async Task Selecting_ticket_loads_detail_and_session_expiry_is_exposed()
    {
        var api = new FakeTicketApi();
        var session = new SessionState();
        var queue = new WorkQueueViewModel(api, session) { SearchDebounce = TimeSpan.Zero };
        var detail = new TicketDetailViewModel(api, session);
        var shell = new ShellViewModel(queue, detail, session, "MOCK");
        await queue.RefreshAsync();

        queue.SelectedTicket = queue.Tickets.First(t => t.Id == "T-1002");

        Assert.Equal("T-1002", detail.TicketId);

        api.NextError = new ApiError(ApiErrorKind.Unauthorized);
        await queue.RefreshAsync();
        Assert.True(shell.IsSessionExpired);

        await shell.RetryAfterSessionCommand.ExecuteAsync(null);
        Assert.False(shell.IsSessionExpired);
    }
}
