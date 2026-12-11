using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Run against the DEMO adapter (synthetic). Not backend integration evidence.
[Trait("Kind", "Mock")]
public class WorkQueueViewModelTests
{
    private readonly DemoTicketApi _api = new();
    private readonly SessionState _session = TestSupport.SignedInTechnician();

    private WorkQueueViewModel Create() => new(_api, _session);

    [Fact]
    public async Task Refresh_loads_rows_with_text_status()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(3, vm.Tickets.Count);
        Assert.Null(vm.ErrorMessage);
        Assert.False(vm.IsLoading);
        // Plain label: the view draws the icon, because Unicode glyphs render as empty boxes without the symbol font.
        Assert.Equal("Assigned", vm.Tickets.Single(t => t.Id == DemoTicketApi.AssignedTicketId).StatusText);
    }

    [Fact]
    public async Task Search_and_status_filter_narrow_loaded_rows_and_clearing_restores()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);

        vm.StatusFilter = TicketStatus.InProgress;
        Assert.Equal([DemoTicketApi.InProgressTicketId], vm.Tickets.Select(t => t.Id));

        vm.StatusFilter = null;
        vm.SearchText = "LAPTOP";
        Assert.Equal([DemoTicketApi.AssignedTicketId], vm.Tickets.Select(t => t.Id));
        Assert.Contains("1 of 3", vm.Summary);

        vm.SearchText = string.Empty;
        Assert.Equal(3, vm.Tickets.Count);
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

        Assert.Equal(3, vm.Tickets.Count);
        Assert.Contains("c-1", vm.ErrorMessage);
        Assert.False(vm.IsLoading);
        Assert.False(_session.IsExpired);
    }

    [Fact]
    public async Task Unauthorized_marks_session_expired_and_keeps_rows()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);
        _api.NextError = new ApiError(ApiErrorKind.Unauthorized);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.True(_session.IsExpired);
        Assert.Equal(3, vm.Tickets.Count);
    }

    [Fact]
    public async Task Selection_survives_refresh_when_ticket_still_listed()
    {
        var vm = Create();
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.SelectedTicket = vm.Tickets.First(t => t.Id == DemoTicketApi.InProgressTicketId);

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(DemoTicketApi.InProgressTicketId, vm.SelectedTicket?.Id);
    }

    [Fact]
    public async Task Load_more_appends_next_page_until_exhausted()
    {
        var vm = new WorkQueueViewModel(new PagedApi(120), _session);

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(50, vm.Tickets.Count);
        Assert.True(vm.HasMore);

        await vm.LoadMoreCommand.ExecuteAsync(null);
        await vm.LoadMoreCommand.ExecuteAsync(null);
        Assert.Equal(120, vm.Tickets.Count);
        Assert.False(vm.HasMore);
    }

    private sealed class PagedApi(int total) : ITicketApi
    {
        public Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct)
        {
            var skip = cursor is null ? 0 : int.Parse(cursor);
            var items = Enumerable.Range(skip, Math.Min(limit, total - skip)).Select(i =>
                new Ticket(Guid.NewGuid(), Guid.Empty, Guid.Empty, null, $"t{i}", "d", "Web", TicketStatus.Open, 1, string.Empty, 1, null, DateTimeOffset.UtcNow, "\"1\"")).ToList();
            return Task.FromResult(ApiResult<TicketPage>.Ok(new TicketPage(items, skip + limit < total ? (skip + limit).ToString() : null)));
        }

        public Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string key, string? note, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string key, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string key, CancellationToken ct, Goldtech.Desktop.Core.AiDraft.DraftOrigin? origin = null) => throw new NotSupportedException();

        public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string key, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string key, string? pendingReason, string? pendingNote, CancellationToken ct) => throw new NotSupportedException();

        public Task<ApiResult<Ticket>> SaveDiagnosisAsync(
            Guid id, string diagnosis, string evidence, string etag, string key, CancellationToken ct,
            string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved) => throw new NotSupportedException();

        public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string text, string etag, string key, CancellationToken ct) => throw new NotSupportedException();
    }
}
