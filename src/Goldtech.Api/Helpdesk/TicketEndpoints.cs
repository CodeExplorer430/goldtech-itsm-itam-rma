using System.Security.Claims;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Goldtech.Api.Helpdesk;

public record TicketPage(List<Ticket> Items, string? NextCursor);
public record HistoryPage(List<AuditEvent> Items, long? NextCursor);
public record CreateTicket(string Title, string Description, string SourceChannel = "Web", Guid? RequesterId = null);
public record TicketCommand(Guid? TechnicianId = null, string? Text = null);
public static class TicketEndpoints
{
    private static Guid Actor(HttpContext c) => Guid.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static IQueryable<Ticket> Visible(Database db, HttpContext c) => c.User.IsInRole("Supervisor") ? db.Tickets : db.Tickets.Where(t => t.RequesterId == Actor(c) || (c.User.IsInRole("Technician") && t.TechnicianId == Actor(c)));
    private static IResult Error(int status, string code) => Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?> { ["code"] = code });
    public static void MapTicketEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/v1/tickets").WithTags("Tickets").RequireAuthorization();
        g.MapGet("", async (HttpContext c, Database db, string? cursor, int? limit) =>
        {
            var size = limit ?? 25;
            if (size < 1 || size > 100) return Error(400, "invalid_page");
            var q = Visible(db, c);
            if (cursor is not null)
            {
                try
                {
                    var parts = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor)).Split('|');
                    if (parts.Length != 2) return Error(400, "invalid_cursor");
                    var time = DateTimeOffset.ParseExact(parts[0], "O", System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime();
                    var id = Guid.Parse(parts[1]);
                    q = q.Where(t => t.CreatedAt < time || (t.CreatedAt == time && t.Id.CompareTo(id) > 0));
                }
                catch (Exception e) when (e is FormatException or IndexOutOfRangeException) { return Error(400, "invalid_cursor"); }
            }
            var items = await q.OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            var page = items.Take(size).ToList();
            var next = items.Count > size ? Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{page[^1].CreatedAt:O}|{page[^1].Id}")) : null;
            return Results.Ok(new TicketPage(page, next));
        }).Produces<TicketPage>();
        g.MapGet("/{id:guid}", async (Guid id, HttpContext c, Database db) =>
        {
            var t = await Visible(db, c).SingleOrDefaultAsync(t => t.Id == id, c.RequestAborted);
            if (t is null) return Error(404, "not_found");
            c.Response.Headers.ETag = $"\"{t.Version}\"";
            return Results.Ok(t);
        }).Produces<Ticket>();
        g.MapGet("/{id:guid}/history", async (Guid id, HttpContext c, Database db, long? after, int? limit) =>
        {
            if (!await Visible(db, c).AnyAsync(t => t.Id == id, c.RequestAborted)) return Error(404, "not_found");
            var size = limit ?? 25;
            if (size < 1 || size > 100 || after < 0) return Error(400, "invalid_page");
            var events = await db.Events.Where(e => e.TicketId == id && e.Id > (after ?? 0)).OrderBy(e => e.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            return Results.Ok(new HistoryPage(events.Take(size).ToList(), events.Count > size ? (long?)events[size - 1].Id : null));
        }).Produces<HistoryPage>();
        g.MapPost("", async (CreateTicket input, HttpContext c, Database db) =>
        {
            var actor = Actor(c);
            if (string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 200 || string.IsNullOrWhiteSpace(input.Description) || input.Description.Length > 10000 || !new[] { "Web", "Phone", "Viber", "WalkIn" }.Contains(input.SourceChannel)) return Error(400, "invalid_ticket");
            var requester = input.RequesterId ?? actor;
            if ((requester != actor || input.SourceChannel != "Web") && !c.User.IsInRole("Supervisor")) return Error(403, "manual_intake_forbidden");
            if (!await db.Users.AnyAsync(u => u.Id == requester && u.Enabled)) return Error(400, "invalid_requester");
            return await Execute(c, db, "create", input, async () =>
            {
                var ticket = new Ticket { Id = Guid.NewGuid(), RequesterId = requester, ReportedBy = actor, Title = input.Title.Trim(), Description = input.Description, SourceChannel = input.SourceChannel, CreatedAt = DateTimeOffset.UtcNow };
                db.Tickets.Add(ticket);
                AddEvent(db, ticket.Id, actor, "create", input.Description);
                await Task.CompletedTask;
                return ticket;
            });
        }).Produces<Ticket>(201);
        foreach (var operation in new[] { "assign", "start", "worklogs", "resolve", "close", "reopen" })
        {
            var op = operation;
            g.MapPost("/{id:guid}/" + op, async (Guid id, TicketCommand input, HttpContext c, Database db) =>
            {
                if (input.Text?.Length > 10000) return Error(400, "invalid_text");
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
                        if (ticket.Status is not ("Open" or "Assigned")) throw new CommandError(409, "invalid_transition");
                        var target = await db.Users.FindAsync(input.TechnicianId);
                        if (target is null || !target.Enabled || !await db.UserRoles.AnyAsync(ur => ur.UserId == target.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Technician"))) throw new CommandError(400, "invalid_technician");
                        auditText = JsonSerializer.Serialize(new { previousTechnicianId = ticket.TechnicianId, technicianId = target.Id, note = input.Text });
                        ticket.TechnicianId = target.Id; ticket.Status = "Assigned";
                    }
                    else if (op is "start" or "worklogs" or "resolve")
                    {
                        if (!technician) throw new CommandError(403, "technician_required");
                        if (op == "start" && ticket.Status == "Assigned") ticket.Status = "InProgress";
                        else if (op == "resolve" && ticket.Status == "InProgress" && !string.IsNullOrWhiteSpace(input.Text)) ticket.Status = "Resolved";
                        else if (op != "worklogs" || ticket.Status != "InProgress" || string.IsNullOrWhiteSpace(input.Text)) throw new CommandError(409, "invalid_transition");
                    }
                    else
                    {
                        if (ticket.RequesterId != actor) throw new CommandError(403, "requester_required");
                        if (ticket.Status != "Resolved") throw new CommandError(409, "invalid_transition");
                        ticket.Status = op == "close" ? "Closed" : "Assigned";
                    }
                    ticket.Version++;
                    AddEvent(db, id, actor, op, auditText);
                    return ticket;
                });
            }).Produces<Ticket>();
        }
    }
    private static void AddEvent(Database db, Guid id, Guid actor, string action, string? text) => db.Events.Add(new AuditEvent { TicketId = id, ActorId = actor, Action = action, Text = text, At = DateTimeOffset.UtcNow });
    private sealed class CommandError(int status, string code) : Exception(code) { public int Status { get; } = status; }
    private static async Task<IResult> Execute(HttpContext c, Database db, string operation, object input, Func<Task<Ticket>> mutate)
    {
        var key = c.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128) return Error(400, "idempotency_key_required");
        var actor = Actor(c);
        var hash = SessionAuth.Hash(JsonSerializer.Serialize(input) + c.Request.Headers.IfMatch);
        await using var transaction = await db.Database.BeginTransactionAsync(c.RequestAborted);
        // Serialize retries for the same actor/operation/key, including races before the result exists.
        var lockId = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{actor}/{operation}/{key}")));
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", c.RequestAborted);
        if (operation != "create" && Guid.TryParse(operation.Split('/')[0], out var resourceId) &&
            !await Visible(db, c).AnyAsync(t => t.Id == resourceId, c.RequestAborted)) return Error(404, "not_found");
        var prior = await db.Commands.SingleOrDefaultAsync(x => x.ActorId == actor && x.Operation == operation && x.Key == key, c.RequestAborted);
        if (prior is not null && prior.ExpiresAt > DateTimeOffset.UtcNow)
        {
            if (prior.RequestHash != hash) return Error(409, "idempotency_mismatch");
            c.Response.Headers.ETag = $"\"{prior.Version}\"";
            return Results.Content(prior.Response, "application/json", statusCode: operation == "create" ? 201 : 200);
        }
        if (prior is not null) db.Commands.Remove(prior);
        try
        {
            var ticket = await mutate();
            var response = JsonSerializer.Serialize(ticket, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            db.Commands.Add(new CommandResult { ActorId = actor, Operation = operation, Key = key, RequestHash = hash, Response = response, Version = ticket.Version, ExpiresAt = DateTimeOffset.UtcNow.AddHours(24) });
            await db.SaveChangesAsync(c.RequestAborted);
            await transaction.CommitAsync(c.RequestAborted);
            c.Response.Headers.ETag = $"\"{ticket.Version}\"";
            return Results.Content(response, "application/json", statusCode: operation == "create" ? 201 : 200);
        }
        catch (CommandError e) { return Error(e.Status, e.Message); }
        catch (DbUpdateConcurrencyException) { return Error(412, "stale_version"); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" }) { return Error(409, "conflict"); }
    }
}
