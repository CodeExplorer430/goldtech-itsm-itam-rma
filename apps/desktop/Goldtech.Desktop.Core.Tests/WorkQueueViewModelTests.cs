using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// All scenarios run against FakeTicketApi (MOCK, synthetic data). They are not backend integration evidence.
[Trait("Kind", "Mock")]
public class WorkQueueViewModelTests
{
    private readonly FakeTicketApi _api = new();
    private readonly SessionState _session = new();

    private WorkQueueViewModel Create() => new(_api, _session) { SearchDebounce = TimeSpan.Zero };

    [Fact]
    public async Task Refresh_loads_rows_with_text_status_and_priority()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(4, vm.Tickets.Count);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsLoading);
        Assert.Contains("Assigned", vm.Tickets.Single(t => t.Id == "T-1001").StatusText);
        Assert.Contains("High", vm.Tickets.Single(t => t.Id == "T-1001").PriorityText);
    }

    [Fact]
    public async Task Search_and_filters_narrow_rows_and_clearing_restores()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        vm.StatusFilter = TicketStatus.InProgress;
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(["T-1002"], vm.Tickets.Select(t => t.Id));

        vm.StatusFilter = null;
        vm.SearchText = "laptop";
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(["T-1001"], vm.Tickets.Select(t => t.Id));

        vm.SearchText = string.Empty;
        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(4, vm.Tickets.Count);
    }

    [Theory]
    [InlineData(ApiErrorKind.Network)]
    [InlineData(ApiErrorKind.Server)]
    [InlineData(ApiErrorKind.Forbidden)]
    public async Task Failure_shows_message_and_keeps_previous_rows(ApiErrorKind kind)
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        _api.NextError = new ApiError(kind, "c-1");
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(4, vm.Tickets.Count);
        Assert.Contains("c-1", vm.ErrorMessage);
        Assert.False(vm.IsLoading);
        Assert.False(_session.IsExpired);
    }

    [Fact]
    public async Task Unauthorized_marks_session_expired()
    {
        var vm = Create();
        _api.NextError = new ApiError(ApiErrorKind.Unauthorized);
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.NotNull(vm.ErrorMessage);
    }

    [Fact]
    public async Task Selection_survives_refresh_when_ticket_still_listed()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedTicket = vm.Tickets.First(t => t.Id == "T-1002");

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("T-1002", vm.SelectedTicket?.Id);
    }
}
