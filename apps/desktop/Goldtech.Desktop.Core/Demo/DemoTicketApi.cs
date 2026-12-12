using System.Text.Json;
using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Demo;

/// <summary>
/// DEMO / TEST ONLY. In-memory API with synthetic data that mimics the documented contract rules (ETag 412, idempotent
/// replay, lifecycle, claim and verification gates). It is NOT evidence of backend integration. Set <see cref="NextError"/> to
/// inject one failure, <see cref="Gate"/> to simulate a slow server, <see cref="BumpVersion"/> to simulate another editor.
/// </summary>
public sealed class DemoTicketApi : ITicketApi
{
    public static readonly Guid TechnicianId = new("d4e5f6a7-0000-4000-8000-0000000000a1");
    public static readonly Guid AssignedTicketId = new("a1b2c3d4-0000-4000-8000-000000000001");
    public static readonly Guid InProgressTicketId = new("b2c3d4e5-0000-4000-8000-000000000002");
    public static readonly Guid ResolvedTicketId = new("c3d4e5f6-0000-4000-8000-000000000003");
    public static readonly Guid UnassignedTicketId = new("e5f6a7b8-0000-4000-8000-000000000004");

    private static readonly Guid Requester = new("00000000-0000-0000-0000-0000000000b1");
    private static readonly Guid OtherTechnician = new("00000000-0000-4000-8000-0000000000a9");
    private readonly object _gate = new();
    private readonly Dictionary<Guid, Ticket> _tickets = [];
    private readonly Dictionary<Guid, List<HistoryEntry>> _history = [];
    private readonly Dictionary<Guid, Diagnosis> _diagnoses = [];
    private readonly Dictionary<string, (string Signature, Ticket Result)> _replay = [];
    private readonly List<RecordedOrigin> _origins = [];
    private long _eventId;

    public DemoTicketApi()
    {
        Seed(AssignedTicketId, "Laptop will not boot", TicketStatus.Assigned, "Device shows a black screen after the logo.", 3, TechnicianId, "LAP-042", "HQ 2F", "Finance");
        Seed(InProgressTicketId, "Printer offline on 2nd floor", TicketStatus.InProgress, "Shared printer shows offline since morning.", 2, TechnicianId, "PRN-011", "HQ 2F", "Operations");
        Seed(ResolvedTicketId, "Monitor flicker", TicketStatus.Resolved, "Flickers at 60Hz.", 1, TechnicianId, "MON-029", "HQ 3F", "HR");
        Seed(UnassignedTicketId, "Barcode scanner drops USB connection", TicketStatus.Open, "Scanner disconnects every few minutes on front counter.", 1, null, "SCN-008", "Branch 1", "Retail Desk");
    }

    public ApiError? NextError { get; set; }

    /// <summary>When true, ClaimAsync treats tickets assigned to other technicians as visible (supervisor scope) instead of privacy-safe 404.</summary>
    public bool CallerIsSupervisor { get; set; }

    public int WriteCount { get; private set; }

    /// <summary>Draft origins retained by accepted AI drafts (demo mirror of the server's immutable record).</summary>
    public IReadOnlyList<RecordedOrigin> Origins
    {
        get
        {
            lock (_gate)
            {
                return [.. _origins];
            }
        }
    }

    public sealed record RecordedOrigin(Guid TicketId, string SourceText, string AcceptedText, long AcceptedTicketVersion);

    public Task? Gate { get; set; }

    public void BumpVersion(Guid id)
    {
        lock (_gate)
        {
            var t = _tickets[id];
            _tickets[id] = t with { Version = t.Version + 1, ETag = $"\"{t.Version + 1}\"" };
        }
    }

    /// <summary>Simulates another technician claiming or being assigned an open ticket.</summary>
    public void AssignToOther(Guid id)
    {
        lock (_gate)
        {
            var t = _tickets[id];
            _tickets[id] = t with { TechnicianId = OtherTechnician, Status = TicketStatus.Assigned, Version = t.Version + 1, ETag = $"\"{t.Version + 1}\"" };
            _history[id].Add(new HistoryEntry(++_eventId, OtherTechnician, "claim", null, DateTimeOffset.UtcNow));
        }
    }

    /// <summary>Simulates the ticket already being assigned to the signed-in demo technician.</summary>
    public void AssignToSelf(Guid id)
    {
        lock (_gate)
        {
            var t = _tickets[id];
            _tickets[id] = t with { TechnicianId = TechnicianId, Status = TicketStatus.Assigned, Version = t.Version + 1, ETag = $"\"{t.Version + 1}\"" };
            _history[id].Add(new HistoryEntry(++_eventId, TechnicianId, "assign", null, DateTimeOffset.UtcNow));
        }
    }

    /// <summary>Mirrors the requester reopening a resolved ticket: a new work cycle, assigned again, unverified.</summary>
    public void Reopen(Guid id)
    {
        lock (_gate)
        {
            var t = _tickets[id];
            _diagnoses.Remove(id);
            _tickets[id] = t with { Status = TicketStatus.Assigned, WorkCycle = t.WorkCycle + 1, VerifiedDiagnosisId = null, Version = t.Version + 1, ETag = $"\"{t.Version + 1}\"" };
            _history[id].Add(new HistoryEntry(++_eventId, Requester, "reopen", null, DateTimeOffset.UtcNow));
        }
    }

    public Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return Task.FromResult(ApiResult<TicketPage>.Fail(error));
            }

            var rows = _tickets.Values.Where(t => t.TechnicianId == TechnicianId).OrderByDescending(t => t.CreatedAt).ToList();
            var skip = cursor is null ? 0 : int.Parse(cursor, System.Globalization.CultureInfo.InvariantCulture);
            var page = rows.Skip(skip).Take(limit).ToList();
            var next = skip + limit < rows.Count ? (skip + limit).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            return Task.FromResult(ApiResult<TicketPage>.Ok(new TicketPage(page, next)));
        }
    }

    public Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return Task.FromResult(ApiResult<UnassignedTicketPage>.Fail(error));
            }

            var rows = _tickets.Values
                .Where(t => t.Status == TicketStatus.Open && t.TechnicianId is null)
                .OrderByDescending(t => t.CreatedAt)
                .Select(t => new UnassignedTicketSummary(t.Id, t.Title, t.SourceChannel, t.Status, t.CreatedAt, t.Version, t.EquipmentReference, t.Location, t.Department))
                .ToList();
            var skip = cursor is null ? 0 : int.Parse(cursor, System.Globalization.CultureInfo.InvariantCulture);
            var page = rows.Skip(skip).Take(limit).ToList();
            var next = skip + limit < rows.Count ? (skip + limit).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            return Task.FromResult(ApiResult<UnassignedTicketPage>.Ok(new UnassignedTicketPage(page, next)));
        }
    }

    public Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return Task.FromResult(ApiResult<TicketDetail>.Fail(error));
            }

            if (!_tickets.TryGetValue(id, out var ticket))
            {
                return Task.FromResult(ApiResult<TicketDetail>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found")));
            }

            _diagnoses.TryGetValue(id, out var diagnosis);
            return Task.FromResult(ApiResult<TicketDetail>.Ok(new TicketDetail(ticket, diagnosis, [.. _history[id]])));
        }
    }

    public async Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string key, string? note, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Gate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return ApiResult<Ticket>.Fail(error);
            }

            if (!_tickets.TryGetValue(id, out var ticket))
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));
            }

            if (ticket.TechnicianId is not null && ticket.TechnicianId != TechnicianId && !CallerIsSupervisor)
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));
            }

            var signature = $"claim|{id}|{etag}|{note ?? string.Empty}";
            if (_replay.TryGetValue(key, out var prior))
            {
                return prior.Signature == signature
                    ? ApiResult<Ticket>.Ok(prior.Result)
                    : ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "idempotency_conflict"));
            }

            if (ticket.TechnicianId is not null)
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "already_assigned"));
            }

            if (ticket.Status != TicketStatus.Open)
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "invalid_transition"));
            }

            if (etag != ticket.ETag)
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.StaleVersion, Code: "stale_version"));
            }

            WriteCount++;
            var updated = ticket with
            {
                TechnicianId = TechnicianId,
                Status = TicketStatus.Assigned,
                Version = ticket.Version + 1,
                ETag = $"\"{ticket.Version + 1}\"",
            };
            _tickets[id] = updated;
            _history[id].Add(new HistoryEntry(++_eventId, TechnicianId, "claim", JsonSerializer.Serialize(new { technicianId = TechnicianId, note }), DateTimeOffset.UtcNow));
            _replay[key] = (signature, updated);
            return ApiResult<Ticket>.Ok(updated);
        }
    }

    public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string key, CancellationToken ct) =>
        Write(id, "start", string.Empty, etag, key, t => t.Status == TicketStatus.Assigned, t => t with { Status = TicketStatus.InProgress }, null, ct);

    public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string key, CancellationToken ct, DraftOrigin? origin = null) =>
        Write(id, HistoryEntry.WorkLogAction, text, etag, key, t => t.Status == TicketStatus.InProgress && !string.IsNullOrWhiteSpace(text), t => t, text, ct, origin: origin);

    public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string key, CancellationToken ct) =>
        Write(id, "findings", text, etag, key, t => t.Status == TicketStatus.InProgress && !string.IsNullOrWhiteSpace(text), t =>
        {
            _diagnoses.Remove(id); // new findings clear the active verification (ADR-0007)
            return t with { Findings = text, VerifiedDiagnosisId = null };
        }, text, ct);

    public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string key, string? pendingReason, string? pendingNote, CancellationToken ct)
    {
        if (pendingReason is not null && !TicketPresentation.PendingReasons.Contains(pendingReason))
        {
            return Task.FromResult(ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Validation, Code: "invalid_pending_reason")));
        }

        if (pendingNote?.Length > 1000)
        {
            return Task.FromResult(ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Validation, Code: "invalid_text")));
        }

        var normalizedNote = pendingReason is null || string.IsNullOrWhiteSpace(pendingNote) ? null : pendingNote.Trim();
        var audit = JsonSerializer.Serialize(new { pendingReason, pendingNote = normalizedNote });
        return Write(
            id,
            "pending",
            $"{pendingReason ?? string.Empty}\u001f{normalizedNote ?? string.Empty}",
            etag,
            key,
            t => t.Status == TicketStatus.InProgress,
            t => t with { PendingReason = pendingReason, PendingNote = normalizedNote },
            audit,
            ct);
    }

    public Task<ApiResult<Ticket>> SaveDiagnosisAsync(
        Guid id, string diagnosis, string evidence, string etag, string key, CancellationToken ct,
        string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved)
    {
        if (string.IsNullOrWhiteSpace(causeStatus) || string.IsNullOrWhiteSpace(outcomeStatus))
        {
            return Task.FromResult(ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Validation, Code: "verification_status_required")));
        }

        if (!TicketPresentation.CauseStatuses.Contains(causeStatus) || !TicketPresentation.OutcomeStatuses.Contains(outcomeStatus))
        {
            return Task.FromResult(ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Validation, Code: "invalid_diagnosis")));
        }

        return Write(
            id,
            "diagnosis",
            $"{diagnosis}\n{evidence}\n{causeStatus}\n{outcomeStatus}",
            etag,
            key,
            t => t.Status == TicketStatus.InProgress && !string.IsNullOrWhiteSpace(diagnosis) && !string.IsNullOrWhiteSpace(evidence),
            t =>
            {
                var d = new Diagnosis(Guid.NewGuid(), t.WorkCycle, TechnicianId, diagnosis, evidence, DateTimeOffset.UtcNow, causeStatus, outcomeStatus);
                _diagnoses[id] = d;
                return t with { VerifiedDiagnosisId = d.Id };
            },
            JsonSerializer.Serialize(new { Text = diagnosis, Evidence = evidence, CauseStatus = causeStatus, OutcomeStatus = outcomeStatus }),
            ct);
    }

    public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string text, string etag, string key, CancellationToken ct) =>
        Write(
            id,
            "resolve",
            text,
            etag,
            key,
            t => t.Status == TicketStatus.InProgress && !string.IsNullOrWhiteSpace(text),
            t => t with { Status = TicketStatus.Resolved, PendingReason = null, PendingNote = null },
            text,
            ct,
            requireDiagnosis: true);

    private async Task<ApiResult<Ticket>> Write(
        Guid id, string op, string payload, string etag, string key, Func<Ticket, bool> allowed, Func<Ticket, Ticket> change, string? auditText,
        CancellationToken ct, bool requireDiagnosis = false, DraftOrigin? origin = null)
    {
        ct.ThrowIfCancellationRequested();
        if (Gate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        lock (_gate)
        {
            if (TakeError() is { } error)
            {
                return ApiResult<Ticket>.Fail(error);
            }

            if (!_tickets.TryGetValue(id, out var ticket) || ticket.TechnicianId != TechnicianId)
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.NotFound, Code: "not_found"));
            }

            var signature = origin is null ? $"{op}|{id}|{etag}|{payload}" : $"{op}|{id}|{etag}|{payload}|draft|{origin.ReviewAccepted}|{origin.SourceText}";
            if (_replay.TryGetValue(key, out var prior))
            {
                return prior.Signature == signature
                    ? ApiResult<Ticket>.Ok(prior.Result)
                    : ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "idempotency_conflict"));
            }

            if (etag != ticket.ETag)
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.StaleVersion, Code: "stale_version"));
            }

            if (!allowed(ticket))
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "invalid_transition"));
            }

            if (requireDiagnosis && (!_diagnoses.TryGetValue(id, out var diagnosis) || !TicketPresentation.IsResolutionEligibleOutcome(diagnosis.OutcomeStatus)))
            {
                return ApiResult<Ticket>.Fail(new ApiError(ApiErrorKind.Rejected, Code: "diagnosis_required"));
            }

            WriteCount++;
            var changed = change(ticket);
            var updated = changed with { Version = ticket.Version + 1, ETag = $"\"{ticket.Version + 1}\"" };
            _tickets[id] = updated;
            _history[id].Add(new HistoryEntry(++_eventId, TechnicianId, op, auditText, DateTimeOffset.UtcNow));
            _replay[key] = (signature, updated);
            if (origin is not null)
            {
                _origins.Add(new RecordedOrigin(id, origin.SourceText, payload, updated.Version));
            }

            return ApiResult<Ticket>.Ok(updated);
        }
    }

    private ApiError? TakeError()
    {
        var error = NextError;
        NextError = null;
        return error;
    }

    private void Seed(
        Guid id, string title, TicketStatus status, string problem, int ageHours, Guid? technicianId,
        string? equipment = null, string? location = null, string? department = null)
    {
        _tickets[id] = new Ticket(
            id, Requester, Requester, technicianId, title, problem, "Web", status, 1, string.Empty, 1, null,
            DateTimeOffset.UtcNow.AddHours(-ageHours), "\"1\"", equipment, location, department);
        _history[id] = [new HistoryEntry(++_eventId, Requester, "create", null, DateTimeOffset.UtcNow.AddHours(-ageHours))];
    }
}
