using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

/// <summary>
/// MOCK in-memory API with synthetic data only. Used for development and unit tests until the real API publishes
/// a contract. It is NOT evidence of backend integration. Set <see cref="NextError"/> to inject one failure.
/// </summary>
public sealed class FakeTicketApi : ITicketApi
{
    private readonly object _gate = new();
    private readonly Dictionary<string, TicketDetail> _tickets = new();
    private readonly Dictionary<string, TicketDetail> _idempotent = new();
    private readonly Dictionary<string, DateTimeOffset> _updated = new();
    private int _version = 1;

    public FakeTicketApi()
    {
        Seed("T-1001", "Laptop will not boot", TicketStatus.Assigned, TicketPriority.High, "Device shows black screen after logo.");
        Seed("T-1002", "Printer offline on 2nd floor", TicketStatus.InProgress, TicketPriority.Medium, "Shared printer shows offline since morning.");
        Seed("T-1003", "Request: replace keyboard", TicketStatus.New, TicketPriority.Low, "Several keys unresponsive.");
        Seed("T-1004", "Monitor flicker", TicketStatus.Resolved, TicketPriority.Medium, "Flickers at 60Hz.");
    }

    public ApiError? NextError { get; set; }

    public int WriteCount { get; private set; }

    /// <summary>When set, work-log writes wait for this task, simulating a slow server.</summary>
    public Task? Gate { get; set; }

    /// <summary>Simulates another user changing the ticket, so the held version becomes stale.</summary>
    public void BumpVersion(string id)
    {
        lock (_gate)
        {
            _tickets[id] = _tickets[id] with { Version = NewVersion() };
        }
    }

    public Task<ApiResult<IReadOnlyList<TicketSummary>>> ListAsync(TicketQuery query, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (TakeError() is { } error)
        {
            return Task.FromResult(ApiResult<IReadOnlyList<TicketSummary>>.Fail(error));
        }

        lock (_gate)
        {
            var rows = _tickets.Values
                .Where(t => query.Status is null || t.Status == query.Status)
                .Where(t => query.Priority is null || t.Priority == query.Priority)
                .Where(t => string.IsNullOrWhiteSpace(query.Search)
                    || t.Title.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
                    || t.Id.Contains(query.Search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(t => t.Id, StringComparer.Ordinal)
                .Select(t => new TicketSummary(t.Id, t.Title, t.Status, t.Priority, "tech.demo", _updated[t.Id]))
                .ToList();
            return Task.FromResult(ApiResult<IReadOnlyList<TicketSummary>>.Ok(rows));
        }
    }

    public Task<ApiResult<TicketDetail>> GetAsync(string id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(Read(id));
        }
    }

    public async Task<ApiResult<TicketDetail>> AddWorkLogAsync(string id, string text, string version, string idempotencyKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Gate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (_idempotent.TryGetValue(idempotencyKey, out var prior))
            {
                return ApiResult<TicketDetail>.Ok(prior);
            }

            var check = Writable(id, version, out var ticket);
            if (check is not null)
            {
                return check;
            }

            var entry = new WorkLogEntry(Guid.NewGuid().ToString("N"), "tech.demo", DateTimeOffset.UtcNow, text);
            return Commit(ticket! with { WorkLogs = [.. ticket.WorkLogs, entry] }, "Added work log", idempotencyKey);
        }
    }

    public Task<ApiResult<TicketDetail>> SaveDiagnosisAsync(string id, string findings, string verifiedDiagnosis, string version, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var check = Writable(id, version, out var ticket);
            return Task.FromResult(check ?? Commit(ticket! with { Findings = findings, VerifiedDiagnosis = verifiedDiagnosis }, "Updated findings/diagnosis", null));
        }
    }

    public Task<ApiResult<TicketDetail>> TransitionAsync(string id, TicketStatus target, string? resolutionSummary, string version, string idempotencyKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_idempotent.TryGetValue(idempotencyKey, out var prior))
            {
                return Task.FromResult(ApiResult<TicketDetail>.Ok(prior));
            }

            var check = Writable(id, version, out var ticket);
            if (check is not null)
            {
                return Task.FromResult(check);
            }

            if (!ticket!.AllowedTransitions.Contains(target)
                || (target == TicketStatus.Resolved
                    && (string.IsNullOrWhiteSpace(ticket.VerifiedDiagnosis) || string.IsNullOrWhiteSpace(resolutionSummary))))
            {
                return Task.FromResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Validation)));
            }

            var next = ticket with
            {
                Status = target,
                ResolutionSummary = resolutionSummary ?? ticket.ResolutionSummary,
                AllowedTransitions = NextAllowed(target),
            };
            return Task.FromResult(Commit(next, $"Status changed to {target.Label()}", idempotencyKey));
        }
    }

    private static IReadOnlyList<TicketStatus> NextAllowed(TicketStatus status) => status switch
    {
        TicketStatus.New => [TicketStatus.Assigned],
        TicketStatus.Assigned => [TicketStatus.InProgress],
        TicketStatus.InProgress => [TicketStatus.Resolved],
        TicketStatus.Resolved => [TicketStatus.Closed, TicketStatus.InProgress],
        _ => [],
    };

    private ApiError? TakeError()
    {
        var error = NextError;
        NextError = null;
        return error;
    }

    private string NewVersion() => $"\"v{_version++}\"";

    private ApiResult<TicketDetail> Read(string id)
    {
        if (TakeError() is { } error)
        {
            return ApiResult<TicketDetail>.Fail(error);
        }

        return _tickets.TryGetValue(id, out var ticket)
            ? ApiResult<TicketDetail>.Ok(ticket)
            : ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.NotFound));
    }

    private ApiResult<TicketDetail>? Writable(string id, string version, out TicketDetail? ticket)
    {
        ticket = null;
        if (TakeError() is { } error)
        {
            return ApiResult<TicketDetail>.Fail(error);
        }

        if (!_tickets.TryGetValue(id, out ticket))
        {
            return ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.NotFound));
        }

        return ticket.Version == version ? null : ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.Conflict));
    }

    private ApiResult<TicketDetail> Commit(TicketDetail updated, string action, string? idempotencyKey)
    {
        WriteCount++;
        var committed = updated with
        {
            Version = NewVersion(),
            History = [.. updated.History, new HistoryEntry(DateTimeOffset.UtcNow, "tech.demo", action)],
        };
        _tickets[committed.Id] = committed;
        _updated[committed.Id] = DateTimeOffset.UtcNow;
        if (idempotencyKey is not null)
        {
            _idempotent[idempotencyKey] = committed;
        }

        return ApiResult<TicketDetail>.Ok(committed);
    }

    private void Seed(string id, string title, TicketStatus status, TicketPriority priority, string problem)
    {
        _tickets[id] = new TicketDetail(id, title, status, priority, problem, string.Empty, string.Empty, string.Empty,
            NewVersion(), NextAllowed(status), [], [new HistoryEntry(DateTimeOffset.UtcNow.AddHours(-2), "requester.demo", "Created")]);
        _updated[id] = DateTimeOffset.UtcNow.AddHours(-1);
    }
}
