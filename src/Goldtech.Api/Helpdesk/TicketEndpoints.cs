using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Goldtech.Api.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Goldtech.Api.Helpdesk;

public static class TicketEndpoints
{
    private static Guid Actor(HttpContext c) => Guid.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static IQueryable<Ticket> Visible(Database db, HttpContext c) =>
        c.User.IsInRole("Supervisor")
            ? db.Tickets
            : db.Tickets.Where(t => t.RequesterId == Actor(c) || (c.User.IsInRole("Technician") && t.TechnicianId == Actor(c)));
    private static bool CanReadTechnical(HttpContext c, Ticket ticket) =>
        c.User.IsInRole("Supervisor") || (c.User.IsInRole("Technician") && ticket.TechnicianId == Actor(c));
    private static Ticket ForRequester(Ticket detachedTicket)
    {
        detachedTicket.Findings = "";
        detachedTicket.VerifiedDiagnosisId = null;
        detachedTicket.PendingNote = null;
        return detachedTicket;
    }
    private static readonly JsonSerializerOptions TicketJson = new(JsonSerializerDefaults.Web);
    private static IResult CommandResponse(string response, bool canReadTechnical, int statusCode) =>
        Results.Content(
            canReadTechnical ? response : JsonSerializer.Serialize(ForRequester(JsonSerializer.Deserialize<Ticket>(response, TicketJson)!), TicketJson),
            "application/json",
            statusCode: statusCode);
    private static IResult Error(int status, string code) =>
        Results.Problem(statusCode: status, title: code, detail: code switch
        {
            "verification_status_required" => "Select a cause status and verification outcome, then submit again.",
            "diagnosis_required" => "Save a current verification with evidence and an eligible outcome before resolving.",
            _ => null
        }, extensions: new Dictionary<string, object?> { ["code"] = code });

    public static void MapTicketEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/v1/tickets").WithTags("Tickets").RequireAuthorization();

        g.MapGet("", async (HttpContext c, Database db, string? cursor, int? limit) =>
        {
            var size = limit ?? 25;
            if (size < 1 || size > 100) return Error(400, "invalid_page");
            var q = Visible(db, c).AsNoTracking();
            if (cursor is not null)
            {
                if (!TicketRules.TryParseCursor(cursor, out var time, out var id)) return Error(400, "invalid_cursor");
                q = q.Where(t => t.CreatedAt < time || (t.CreatedAt == time && t.Id.CompareTo(id) > 0));
            }
            var items = await q.OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            var page = items.Take(size).Select(t => CanReadTechnical(c, t) ? t : ForRequester(t)).ToList();
            var next = items.Count > size ? TicketRules.EncodeCursor(page[^1].CreatedAt, page[^1].Id) : null;
            return Results.Ok(new TicketPage(page, next));
        }).Produces<TicketPage>().WithDescription("List visible tickets. Requester views return empty findings, null verifiedDiagnosisId and null pendingNote.");

        g.MapGet("/unassigned", async (HttpContext c, Database db, string? cursor, int? limit) =>
        {
            if (!c.User.IsInRole("Technician") && !c.User.IsInRole("Supervisor"))
                return Error(403, "unassigned_queue_forbidden");
            var size = limit ?? 25;
            if (size < 1 || size > 100) return Error(400, "invalid_page");
            var q = db.Tickets.AsNoTracking().Where(t => t.Status == "Open" && t.TechnicianId == null);
            if (cursor is not null)
            {
                if (!TicketRules.TryParseCursor(cursor, out var time, out var id)) return Error(400, "invalid_cursor");
                q = q.Where(t => t.CreatedAt < time || (t.CreatedAt == time && t.Id.CompareTo(id) > 0));
            }
            var items = await q
                .OrderByDescending(t => t.CreatedAt)
                .ThenBy(t => t.Id)
                .Take(size + 1)
                .Select(t => new UnassignedTicketSummary(
                    t.Id,
                    t.Title,
                    t.SourceChannel,
                    t.Status,
                    t.CreatedAt,
                    t.Version,
                    t.EquipmentReference,
                    t.Location,
                    t.Department))
                .ToListAsync(c.RequestAborted);
            var page = items.Take(size).ToList();
            var next = items.Count > size ? TicketRules.EncodeCursor(page[^1].CreatedAt, page[^1].Id) : null;
            return Results.Ok(new UnassignedTicketPage(page, next));
        }).Produces<UnassignedTicketPage>().WithDescription("List minimized eligible Open unassigned tickets for Technician or Supervisor. Withholds description, requester, findings, diagnosis and history until claimed or assigned.");

        g.MapGet("/{id:guid}", async (Guid id, HttpContext c, Database db) =>
        {
            var t = await Visible(db, c).AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, c.RequestAborted);
            if (t is null) return Error(404, "not_found");
            c.Response.Headers.ETag = $"\"{t.Version}\"";
            return Results.Ok(CanReadTechnical(c, t) ? t : ForRequester(t));
        }).Produces<Ticket>().WithDescription("Read a visible ticket. Requester views return empty findings, null verifiedDiagnosisId and null pendingNote.");

        g.MapGet("/{id:guid}/history", async (Guid id, HttpContext c, Database db, long? after, int? limit) =>
        {
            var ticket = await Visible(db, c).AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, c.RequestAborted);
            if (ticket is null) return Error(404, "not_found");
            var size = limit ?? 25;
            if (size < 1 || size > 100 || after < 0) return Error(400, "invalid_page");
            var query = db.Events.AsNoTracking().Where(e => e.TicketId == id && e.Id > (after ?? 0));
            var technical = CanReadTechnical(c, ticket);
            if (!technical)
                query = query.Where(e => e.Action == "create" || e.Action == "assign" || e.Action == "claim" ||
                    e.Action == "start" || e.Action == "resolve" || e.Action == "close" || e.Action == "reopen");
            var events = await query.OrderBy(e => e.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            var page = events.Take(size).ToList();
            if (!technical)
                foreach (var entry in page.Where(e => e.Action is "assign" or "claim" or "start")) entry.Text = null;
            else
                await HideUnprovenDiagnosisStatuses(db, id, page, c.RequestAborted);
            return Results.Ok(new HistoryPage(page, events.Count > size ? (long?)events[size - 1].Id : null));
        }).Produces<HistoryPage>().WithDescription("Read visible history. Requesters see intake, assignment/claim and status changes, and resolution. Internal events (including pending updates) are filtered before pagination. Assignment, claim and start text is withheld.");

        g.MapGet("/{id:guid}/draft-origins", async (Guid id, HttpContext c, Database db, Guid? after, int? limit) =>
        {
            var ticket = await Visible(db, c).AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, c.RequestAborted);
            if (ticket is null) return Error(404, "not_found");
            var size = limit ?? 25;
            if (size is < 1 or > 100) return Error(400, "invalid_page");
            var query = db.DraftOrigins.AsNoTracking().Where(x => x.TicketId == id && (!after.HasValue || x.Id.CompareTo(after.Value) > 0));
            if (!CanReadTechnical(c, ticket))
            {
                var actor = Actor(c);
                query = query.Where(x => x.Operation == "ticket_description" && x.ActorId == actor);
            }
            var rows = await query.OrderBy(x => x.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            return Results.Ok(new DraftOriginPage(rows.Take(size).ToList(), rows.Count > size ? rows[size - 1].Id : null));
        }).Produces<DraftOriginPage>().WithDescription("Read accepted draft origins. Requesters see only their own ticket-description originals. Assigned technicians and supervisors can read technical origins.");

        g.MapPost("", async (CreateTicket input, HttpContext c, Database db, TimeProvider clock) =>
        {
            var actor = Actor(c);
            if (!ValidOrigin(input.DraftOrigin)) return Error(400, "invalid_draft_origin");
            if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 200
                || string.IsNullOrWhiteSpace(input.Description) || input.Description.Length > 10000
                || InputText.HasAnyNul(input.Title, input.Description)
                || !TicketRules.SourceChannels.Contains(input.SourceChannel)
                || !TicketRules.TryNormalizeOptionalContext(input.EquipmentReference, out var equipmentReference)
                || !TicketRules.TryNormalizeOptionalContext(input.Location, out var location)
                || !TicketRules.TryNormalizeOptionalContext(input.Department, out var department))
                return Error(400, "invalid_ticket");
            var requester = input.RequesterId ?? actor;
            if ((requester != actor || input.SourceChannel != "Web") && !CanIntake(c)) return Error(403, "manual_intake_forbidden");
            var now = clock.GetUtcNow();
            if (!await db.Users.AnyAsync(u => u.Id == requester && u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now), c.RequestAborted)) return Error(400, "invalid_requester");
            return await Execute(c, db, "create", input, async () =>
            {
                var ticket = new Ticket
                {
                    Id = Guid.NewGuid(),
                    RequesterId = requester,
                    ReportedBy = actor,
                    Title = input.Title.Trim(),
                    Description = input.Description,
                    SourceChannel = input.SourceChannel,
                    EquipmentReference = equipmentReference,
                    Location = location,
                    Department = department,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                db.Tickets.Add(ticket);
                AddEvent(db, ticket.Id, actor, "create", input.Description);
                PreserveOrigin(db, ticket, actor, "ticket_description", input.Description, input.DraftOrigin);
                await Task.CompletedTask;
                return ticket;
            });
        }).Produces<Ticket>(201);

        g.MapPost("/{id:guid}/claim", async (Guid id, ClaimRequest input, HttpContext c, Database db) =>
        {
            if (input.Note?.Length > 10000 || InputText.HasNul(input.Note)) return Error(400, "invalid_text");
            if (!c.User.IsInRole("Technician")) return Error(403, "claim_forbidden");
            return await Execute(c, db, $"{id}/claim", input, async () =>
            {
                var actor = Actor(c);
                var supervisor = c.User.IsInRole("Supervisor");
                var ticket = await db.Tickets.SingleOrDefaultAsync(t => t.Id == id &&
                    ((t.Status == "Open" && t.TechnicianId == null) || t.TechnicianId == actor || supervisor), c.RequestAborted)
                    ?? throw new CommandError(404, "not_found");
                if (!c.Request.Headers.ContainsKey("If-Match")) throw new CommandError(428, "precondition_required");
                if (ticket.TechnicianId is not null) throw new CommandError(409, "already_assigned");
                if (ticket.Status != "Open") throw new CommandError(409, "invalid_transition");
                if (c.Request.Headers.IfMatch != $"\"{ticket.Version}\"") throw new CommandError(412, "stale_version");
                ticket.TechnicianId = actor;
                ticket.Status = "Assigned";
                ticket.Version++;
                AddEvent(db, id, actor, "claim", JsonSerializer.Serialize(new { technicianId = actor, note = input.Note }));
                return ticket;
            }, requireVisibleBeforeMutate: false);
        }).Produces<Ticket>().WithDescription("Atomically claim an Open unassigned ticket as a Technician. Requires If-Match and Idempotency-Key. Assigned tickets cannot be taken over.");

        g.MapGet("/{id:guid}/diagnosis", async (Guid id, HttpContext c, Database db) =>
        {
            var ticket = await Visible(db, c).SingleOrDefaultAsync(t => t.Id == id, c.RequestAborted);
            if (ticket is null) return Error(404, "not_found");
            if (!CanReadTechnical(c, ticket)) return Error(403, "technical_history_forbidden");
            c.Response.Headers.ETag = $"\"{ticket.Version}\"";
            if (ticket.VerifiedDiagnosisId is null) return Results.NoContent();
            var diagnosis = await db.Diagnoses.AsNoTracking().SingleAsync(d => d.Id == ticket.VerifiedDiagnosisId && d.TicketId == id && d.WorkCycle == ticket.WorkCycle, c.RequestAborted);
            if (!diagnosis.ExplicitVerification) { diagnosis.CauseStatus = "LegacyUnknown"; diagnosis.OutcomeStatus = "LegacyUnknown"; }
            return Results.Ok(diagnosis);
        }).Produces<Diagnosis>().Produces(204).WithDescription("Read the current diagnosis as the assigned technician or supervisor. Returns 403 for requester-only access to a visible ticket and 404 outside ticket scope.");

        g.MapPost("/{id:guid}/findings", async (Guid id, FindingsRequest input, HttpContext c, Database db) =>
        {
            if (string.IsNullOrWhiteSpace(input.Text) || input.Text.Length > 10000 || InputText.HasNul(input.Text)) return Error(400, "invalid_text");
            return await Execute(c, db, $"{id}/findings", input, async () =>
            {
                var ticket = await TechnicalTicket(id, c, db);
                ticket.Findings = input.Text;
                ticket.VerifiedDiagnosisId = null;
                ticket.Version++;
                AddEvent(db, id, Actor(c), "findings", input.Text);
                return ticket;
            });
        }).Produces<Ticket>();

        g.MapPost("/{id:guid}/pending", async (Guid id, PendingRequest input, HttpContext c, Database db) =>
        {
            if (input.PendingReason is not null && !TicketRules.PendingReasons.Contains(input.PendingReason))
                return Error(400, "invalid_pending_reason");
            if (input.PendingNote?.Length > 1000 || InputText.HasNul(input.PendingNote)) return Error(400, "invalid_text");
            var normalizedNote = input.PendingReason is null || string.IsNullOrWhiteSpace(input.PendingNote)
                ? null
                : input.PendingNote.Trim();
            return await Execute(c, db, $"{id}/pending", input, async () =>
            {
                var ticket = await TechnicalTicket(id, c, db);
                ticket.PendingReason = input.PendingReason;
                ticket.PendingNote = normalizedNote;
                ticket.Version++;
                AddEvent(db, id, Actor(c), "pending", JsonSerializer.Serialize(new { pendingReason = ticket.PendingReason, pendingNote = ticket.PendingNote }));
                return ticket;
            });
        }).Produces<Ticket>().WithDescription("Set or clear optional pending reason and technician follow-up note while InProgress. Canonical status remains InProgress; auto-cleared on resolve.");

        g.MapPost("/{id:guid}/diagnosis", async (Guid id, DiagnosisRequest input, HttpContext c, Database db) =>
        {
            if (string.IsNullOrWhiteSpace(input.Diagnosis) || input.Diagnosis.Length > 10000
                || string.IsNullOrWhiteSpace(input.Evidence) || input.Evidence.Length > 10000
                || InputText.HasAnyNul(input.Diagnosis, input.Evidence))
                return Error(400, "invalid_diagnosis");
            return await Execute(c, db, $"{id}/diagnosis", input, async () =>
            {
                var ticket = await TechnicalTicket(id, c, db);
                if (input.CauseStatus is null || input.OutcomeStatus is null) throw new CommandError(400, "verification_status_required");
                if (!TicketRules.CauseStatuses.Contains(input.CauseStatus) || !TicketRules.OutcomeStatuses.Contains(input.OutcomeStatus))
                    throw new CommandError(400, "invalid_diagnosis");
                var diagnosis = new Diagnosis
                {
                    Id = Guid.NewGuid(),
                    TicketId = id,
                    WorkCycle = ticket.WorkCycle,
                    VerifiedBy = Actor(c),
                    Text = input.Diagnosis,
                    Evidence = input.Evidence,
                    CauseStatus = input.CauseStatus,
                    OutcomeStatus = input.OutcomeStatus,
                    ExplicitVerification = true,
                    At = DateTimeOffset.UtcNow
                };
                db.Diagnoses.Add(diagnosis);
                ticket.VerifiedDiagnosisId = diagnosis.Id;
                ticket.Version++;
                AddEvent(db, id, Actor(c), "diagnosis", JsonSerializer.Serialize(diagnosis));
                return ticket;
            });
        }).Produces<Ticket>();

        foreach (var operation in new[] { "assign", "start", "worklogs", "resolve", "close", "reopen" })
        {
            var op = operation;
            g.MapPost("/{id:guid}/" + op, async (Guid id, TicketCommand input, HttpContext c, Database db, TimeProvider clock) =>
            {
                if (input.DraftOrigin is not null && (op != "worklogs" || !ValidOrigin(input.DraftOrigin))) return Error(400, "invalid_draft_origin");
                if (input.Text?.Length > 10000 || InputText.HasNul(input.Text)) return Error(400, "invalid_text");
                return await Execute(c, db, $"{id}/{op}", input, async () =>
                {
                    var ticket = await Visible(db, c).SingleOrDefaultAsync(t => t.Id == id, c.RequestAborted) ?? throw new CommandError(404, "not_found");
                    if (!c.Request.Headers.ContainsKey("If-Match")) throw new CommandError(428, "precondition_required");
                    if (c.Request.Headers.IfMatch != $"\"{ticket.Version}\"") throw new CommandError(412, "stale_version");
                    var actor = Actor(c);
                    var auditText = input.Text;
                    var technician = c.User.IsInRole("Technician") && ticket.TechnicianId == actor;
                    if (op == "assign")
                    {
                        if (!c.User.IsInRole("Supervisor")) throw new CommandError(403, "assignment_forbidden");
                        if (ticket.Status is not ("Open" or "Assigned" or "InProgress")) throw new CommandError(409, "invalid_transition");
                        var target = await db.Users.FindAsync([input.TechnicianId], c.RequestAborted);
                        if (target is null || !target.IsActiveAt(clock.GetUtcNow()) || !await db.UserRoles.AnyAsync(ur => ur.UserId == target.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Technician"), c.RequestAborted))
                            throw new CommandError(400, "invalid_technician");
                        auditText = JsonSerializer.Serialize(new { previousTechnicianId = ticket.TechnicianId, technicianId = target.Id, note = input.Text });
                        if (ticket.Status == "InProgress") ticket.VerifiedDiagnosisId = null;
                        ticket.TechnicianId = target.Id;
                        ticket.Status = "Assigned";
                    }
                    else if (op is "start" or "worklogs" or "resolve")
                    {
                        if (!technician) throw new CommandError(403, "technician_required");
                        if (op == "start" && ticket.Status == "Assigned") ticket.Status = "InProgress";
                        else if (op == "resolve" && ticket.Status == "InProgress" && !string.IsNullOrWhiteSpace(input.Text))
                        {
                            if (!await db.Diagnoses.AnyAsync(d =>
                                d.Id == ticket.VerifiedDiagnosisId &&
                                d.TicketId == id &&
                                d.WorkCycle == ticket.WorkCycle &&
                                d.VerifiedBy == actor &&
                                !string.IsNullOrWhiteSpace(d.Evidence) &&
                                d.ExplicitVerification &&
                                TicketRules.ResolutionOutcomes.Contains(d.OutcomeStatus), c.RequestAborted))
                                throw new CommandError(409, "diagnosis_required");
                            ticket.Status = "Resolved";
                            ticket.PendingReason = null;
                            ticket.PendingNote = null;
                        }
                        else if (op != "worklogs" || ticket.Status != "InProgress" || string.IsNullOrWhiteSpace(input.Text))
                            throw new CommandError(409, "invalid_transition");
                    }
                    else
                    {
                        if (ticket.RequesterId != actor) throw new CommandError(403, "requester_required");
                        if (ticket.Status != "Resolved") throw new CommandError(409, "invalid_transition");
                        ticket.Status = op == "close" ? "Closed" : "Assigned";
                        if (op == "reopen") { ticket.WorkCycle++; ticket.VerifiedDiagnosisId = null; }
                    }
                    ticket.Version++;
                    AddEvent(db, id, actor, op, auditText);
                    if (op == "worklogs") PreserveOrigin(db, ticket, actor, "worklog", input.Text!, input.DraftOrigin);
                    return ticket;
                });
            }).Produces<Ticket>();
        }
    }

    private static bool ValidOrigin(DraftOriginInput? origin) =>
        origin is null || (origin.ReviewAccepted && !string.IsNullOrWhiteSpace(origin.SourceText) && origin.SourceText.Length <= 4000 && !InputText.HasNul(origin.SourceText));

    private static void PreserveOrigin(Database db, Ticket ticket, Guid actor, string operation, string accepted, DraftOriginInput? origin)
    {
        if (origin is not null)
        {
            db.DraftOrigins.Add(new AcceptedDraftOrigin
            {
                Id = Guid.CreateVersion7(),
                TicketId = ticket.Id,
                ActorId = actor,
                Operation = operation,
                SourceText = origin.SourceText,
                AcceptedText = accepted,
                AcceptedTicketVersion = ticket.Version,
                At = DateTimeOffset.UtcNow
            });
        }
    }

    private static bool CanIntake(HttpContext c) => c.User.IsInRole("Supervisor") || c.User.IsInRole("Technician");

    private static async Task<Ticket> TechnicalTicket(Guid id, HttpContext c, Database db)
    {
        var ticket = await Visible(db, c).SingleOrDefaultAsync(t => t.Id == id, c.RequestAborted) ?? throw new CommandError(404, "not_found");
        if (!c.User.IsInRole("Technician") || ticket.TechnicianId != Actor(c)) throw new CommandError(403, "technician_required");
        if (!c.Request.Headers.ContainsKey("If-Match")) throw new CommandError(428, "precondition_required");
        if (c.Request.Headers.IfMatch != $"\"{ticket.Version}\"") throw new CommandError(412, "stale_version");
        if (ticket.Status != "InProgress") throw new CommandError(409, "invalid_transition");
        return ticket;
    }

    private static async Task HideUnprovenDiagnosisStatuses(Database db, Guid ticketId, List<AuditEvent> events, CancellationToken ct)
    {
        var entries = new List<(AuditEvent Entry, JsonObject Data, Guid Id)>();
        foreach (var entry in events.Where(e => e.Action == "diagnosis"))
        {
            try
            {
                if (JsonNode.Parse(entry.Text ?? "null") is JsonObject data &&
                    Guid.TryParse((data["Id"] ?? data["id"])?.ToString(), out var id))
                {
                    entries.Add((entry, data, id));
                    continue;
                }
            }
            catch (JsonException) { }
            entry.Text = null;
        }
        if (entries.Count == 0) return;
        var ids = entries.Select(e => e.Id).ToArray();
        var explicitIds = (await db.Diagnoses.AsNoTracking()
            .Where(d => d.TicketId == ticketId && ids.Contains(d.Id) && d.ExplicitVerification)
            .Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        foreach (var (entry, data, id) in entries.Where(e => !explicitIds.Contains(e.Id)))
        {
            foreach (var field in new[] { "CauseStatus", "OutcomeStatus" })
            {
                var keys = data.Select(p => p.Key).Where(k => string.Equals(k, field, StringComparison.OrdinalIgnoreCase)).ToList();
                if (keys.Count == 0) keys.Add(field);
                foreach (var key in keys) data[key] = "LegacyUnknown";
            }
            entry.Text = data.ToJsonString();
        }
    }

    private static void AddEvent(Database db, Guid id, Guid actor, string action, string? text) =>
        db.Events.Add(new AuditEvent { TicketId = id, ActorId = actor, Action = action, Text = text, At = DateTimeOffset.UtcNow });

    private sealed class CommandError(int status, string code) : Exception(code) { public int Status { get; } = status; }

    private static async Task<IResult> Execute(
        HttpContext c,
        Database db,
        string operation,
        object input,
        Func<Task<Ticket>> mutate,
        bool requireVisibleBeforeMutate = true)
    {
        var key = c.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || InputText.HasNul(key)) return Error(400, "idempotency_key_required");
        var actor = Actor(c);
        var hash = (input is DiagnosisRequest ? "v2:" : "") + SessionAuth.Hash(JsonSerializer.Serialize(input) + c.Request.Headers.IfMatch);
        await using var transaction = await db.Database.BeginTransactionAsync(c.RequestAborted);
        // Serialize retries for the same actor/operation/key, including races before the result exists.
        var lockId = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{actor}/{operation}/{key}")));
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", c.RequestAborted);
        Ticket? currentTicket = null;
        Guid resourceId = default;
        var hasResourceId = operation != "create" && Guid.TryParse(operation.Split('/')[0], out resourceId);
        if (hasResourceId && requireVisibleBeforeMutate)
        {
            currentTicket = await Visible(db, c).AsNoTracking().SingleOrDefaultAsync(t => t.Id == resourceId, c.RequestAborted);
            if (currentTicket is null) return Error(404, "not_found");
        }
        var prior = await db.Commands.SingleOrDefaultAsync(x => x.ActorId == actor && x.Operation == operation && x.Key == key, c.RequestAborted);
        if (prior is not null && prior.ExpiresAt > DateTimeOffset.UtcNow)
        {
            if (hasResourceId && !requireVisibleBeforeMutate)
            {
                currentTicket = await Visible(db, c).AsNoTracking().SingleOrDefaultAsync(t => t.Id == resourceId, c.RequestAborted);
                if (currentTicket is null || !c.User.IsInRole("Technician") || currentTicket.TechnicianId != actor) return Error(404, "not_found");
            }
            var action = operation.Split('/')[^1];
            if (action == "assign" && !c.User.IsInRole("Supervisor"))
                return Error(403, "assignment_forbidden");
            if (action is "start" or "worklogs" or "findings" or "pending" or "diagnosis" or "resolve")
                if (currentTicket is null || !c.User.IsInRole("Technician") || currentTicket.TechnicianId != actor)
                    return Error(403, "technician_required");
            if (action is "close" or "reopen" && (currentTicket is null || currentTicket.RequesterId != actor))
                return Error(403, "requester_required");
            var legacyHash = input is DiagnosisRequest legacy
                ? SessionAuth.Hash(JsonSerializer.Serialize(legacy with { CauseStatus = legacy.CauseStatus ?? "ConfirmedCause", OutcomeStatus = legacy.OutcomeStatus ?? "VerifiedResolved" }) + c.Request.Headers.IfMatch)
                : null;
            var earlierHash = input is DiagnosisRequest { CauseStatus: null, OutcomeStatus: null } earlier
                ? SessionAuth.Hash(JsonSerializer.Serialize(new { earlier.Diagnosis, earlier.Evidence }) + c.Request.Headers.IfMatch)
                : null;
            if (prior.RequestHash != hash && prior.RequestHash != legacyHash && prior.RequestHash != earlierHash)
                return Error(409, "idempotency_mismatch");
            if (operation == "create")
            {
                var priorTicket = JsonSerializer.Deserialize<Ticket>(prior.Response, TicketJson)!;
                if (!await Visible(db, c).AnyAsync(t => t.Id == priorTicket.Id, c.RequestAborted) &&
                    !(CanIntake(c) && await db.Tickets.AnyAsync(t => t.Id == priorTicket.Id && t.ReportedBy == actor, c.RequestAborted)))
                    return Error(404, "not_found");
            }
            c.Response.Headers.ETag = $"\"{prior.Version}\"";
            return CommandResponse(prior.Response, currentTicket is not null && CanReadTechnical(c, currentTicket), operation == "create" ? 201 : 200);
        }
        if (prior is not null) db.Commands.Remove(prior);
        try
        {
            var ticket = await mutate();
            var response = JsonSerializer.Serialize(ticket, TicketJson);
            db.Commands.Add(new CommandResult
            {
                ActorId = actor,
                Operation = operation,
                Key = key,
                RequestHash = hash,
                Response = response,
                Version = ticket.Version,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(24)
            });
            await db.SaveChangesAsync(c.RequestAborted);
            await transaction.CommitAsync(c.RequestAborted);
            c.Response.Headers.ETag = $"\"{ticket.Version}\"";
            return CommandResponse(response, CanReadTechnical(c, ticket), operation == "create" ? 201 : 200);
        }
        catch (CommandError e) { return Error(e.Status, e.Message); }
        catch (DbUpdateConcurrencyException) { return requireVisibleBeforeMutate ? Error(412, "stale_version") : Error(404, "not_found"); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" }) { return Error(409, "conflict"); }
    }
}
