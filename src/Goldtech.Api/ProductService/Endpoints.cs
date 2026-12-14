using System.Security.Claims;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Goldtech.Api.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Goldtech.Api.ProductService;

public static class Endpoints
{
    private static Guid Actor(HttpContext c) => Guid.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static bool Staff(HttpContext c) => c.User.IsInRole("ServiceStaff");
    private static IQueryable<ProductServiceCase> Visible(Database db, HttpContext c) => Staff(c) || c.User.IsInRole("Supervisor") ? db.Set<ProductServiceCase>() : db.Set<ProductServiceCase>().Where(x => c.User.IsInRole("Technician") && x.TechnicianId == Actor(c));
    private static bool Text(string? value, int max = 10000) => !string.IsNullOrWhiteSpace(value) && value.Length <= max && !InputText.HasNul(value);
    private static IResult Error(int status, string code) => Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?> { ["code"] = code });
    private static Task<CaseDto> Dto(Database db, ProductServiceCase record, CancellationToken ct) => LoadDto(db, record, ct);
    private static async Task<CaseDto> LoadDto(Database db, ProductServiceCase record, CancellationToken ct) => new(record,
        await db.Set<CustomerProduct>().SingleAsync(x => x.Id == record.ProductId, ct),
        await db.Set<RmaRecord>().SingleAsync(x => x.CaseId == record.Id, ct));
    private static IQueryable<CaseDto> JoinCases(Database db, IQueryable<ProductServiceCase> cases) =>
        from record in cases
        join product in db.Set<CustomerProduct>().AsNoTracking() on record.ProductId equals product.Id
        join rma in db.Set<RmaRecord>().AsNoTracking() on record.Id equals rma.CaseId
        select new CaseDto(record, product, rma);
    public static void MapProductService(this WebApplication app)
    {
        var g = app.MapGroup("/api/v1/product-service-cases").WithTags("Product Service").RequireAuthorization();
        g.MapGet("", async (HttpContext c, Database db, long? after, int? limit) =>
        {
            int count = limit ?? 25;
            if (count is < 1 or > 100 || after < 0) return Error(400, "invalid_page");
            await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, c.RequestAborted);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", c.RequestAborted);
            var minNumber = after ?? 0;
            var rows = await (
                from record in Visible(db, c).AsNoTracking()
                join product in db.Set<CustomerProduct>().AsNoTracking() on record.ProductId equals product.Id
                join rma in db.Set<RmaRecord>().AsNoTracking() on record.Id equals rma.CaseId
                where record.Number > minNumber
                orderby record.Number
                select new CaseDto(record, product, rma)
            ).Take(count + 1).ToListAsync(c.RequestAborted);
            await snapshot.CommitAsync(c.RequestAborted);
            var page = rows.Take(count).ToList();
            return Results.Ok(new CasePage(page, rows.Count > count ? page[^1].Case.Number : null));
        }).Produces<CasePage>();
        g.MapGet("/{id:guid}", async (Guid id, HttpContext c, Database db) =>
        {
            await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, c.RequestAborted);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", c.RequestAborted);
            var dto = await JoinCases(db, Visible(db, c).AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(c.RequestAborted);
            if (dto is null) return Error(404, "not_found");
            await snapshot.CommitAsync(c.RequestAborted);
            c.Response.Headers.ETag = $"\"{dto.Case.Version}\"";
            return Results.Ok(dto);
        }).Produces<CaseDto>();
        g.MapGet("/{id:guid}/history", async (Guid id, HttpContext c, Database db, long? after, int? limit) =>
        {
            int count = limit ?? 25;
            if (count is < 1 or > 100 || after < 0) return Error(400, "invalid_page");
            await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, c.RequestAborted);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", c.RequestAborted);
            if (!await Visible(db, c).AsNoTracking().AnyAsync(x => x.Id == id, c.RequestAborted)) return Error(404, "not_found");
            var rows = await db.Set<ProductServiceEvent>().AsNoTracking().Where(x => x.CaseId == id && x.Id > (after ?? 0)).OrderBy(x => x.Id).Take(count + 1).ToListAsync(c.RequestAborted);
            await snapshot.CommitAsync(c.RequestAborted);
            return Results.Ok(new ServiceHistoryPage(rows.Take(count).ToList(), rows.Count > count ? rows[count - 1].Id : null));
        }).Produces<ServiceHistoryPage>();
        g.MapGet("/{id:guid}/report", async (Guid id, HttpContext c, Database db) =>
        {
            await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, c.RequestAborted);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", c.RequestAborted);
            var dto = await JoinCases(db, Visible(db, c).AsNoTracking().Where(x => x.Id == id)).SingleOrDefaultAsync(c.RequestAborted);
            if (dto is null) return Error(404, "not_found");
            await snapshot.CommitAsync(c.RequestAborted);
            return Results.Ok(new ServiceReport(dto, "", "", dto.Case.Status is not ("Assessed" or "Released")));
        }).Produces<ServiceReport>();
        g.MapPost("", async (IntakeRequest input, HttpContext c, Database db) =>
        {
            if (!Staff(c)) return Error(403, "service_staff_required");
            if (!Text(input.CustomerReference, 200) || !Text(input.Model, 200) || !Text(input.SerialNumber, 200) || !Text(input.ReportedIssue) || !Text(input.IntakeCondition)) return Error(400, "invalid_intake");
            return await Execute(c, db, "create", input, async () =>
            {
                var number = await db.Database.SqlQuery<long>($"SELECT nextval('product_service_number') AS \"Value\"").SingleAsync(c.RequestAborted);
                var product = new CustomerProduct { Id = Guid.NewGuid(), CustomerReference = input.CustomerReference, Model = input.Model, SerialNumber = input.SerialNumber };
                var record = new ProductServiceCase { Id = Guid.NewGuid(), Number = number, ProductId = product.Id, IntakeBy = Actor(c), ReceivedAt = DateTimeOffset.UtcNow, ReportedIssue = input.ReportedIssue, IntakeCondition = input.IntakeCondition };
                var rma = new RmaRecord { Id = Guid.NewGuid(), CaseId = record.Id, Reference = $"GT-RMA-{number:D6}" };
                db.AddRange(product, record, rma);
                AddEvent(db, record, Actor(c), "intake", input.ReportedIssue);
                return new CaseDto(record, product, rma);
            });
        }).Produces<CaseDto>(201);
        foreach (var operation in new[] { "assign", "start", "assessment", "complete", "release" })
        {
            var op = operation;
            g.MapPost("/{id:guid}/" + op, async (Guid id, ServiceCommand input, HttpContext c, Database db, TimeProvider clock) =>
            {
                if (input.Findings?.Length > 10000 || input.Evidence?.Length > 10000 || input.Disposition?.Length > 200 || input.RecipientReference?.Length > 200 || input.ExternalApprovalReference?.Length > 200 || input.Reason?.Length > 1000 || InputText.HasAnyNul(input.Findings, input.Evidence, input.Disposition, input.RecipientReference, input.ExternalApprovalReference, input.Reason)) return Error(400, "invalid_command");
                return await Execute(c, db, $"{id}/{op}", input, async () =>
                {
                    var record = await Visible(db, c).SingleOrDefaultAsync(x => x.Id == id, c.RequestAborted) ?? throw new Rejected(404, "not_found");
                    if (!c.Request.Headers.ContainsKey("If-Match")) throw new Rejected(428, "precondition_required");
                    if (c.Request.Headers.IfMatch != $"\"{record.Version}\"") throw new Rejected(412, "stale_version");
                    var technical = c.User.IsInRole("Technician") && record.TechnicianId == Actor(c);
                    string? eventDetail = null;
                    if (op == "assign")
                    {
                        if (!c.User.IsInRole("Supervisor")) throw new Rejected(403, "supervisor_required");
                        if (record.Status is not ("Received" or "Assigned" or "Assessing")) throw new Rejected(409, "invalid_transition");
                        var now = clock.GetUtcNow();
                        if (input.TechnicianId is null || !await db.Users.AnyAsync(u => u.Id == input.TechnicianId && u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now) && db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Technician")), c.RequestAborted)) throw new Rejected(400, "invalid_technician");
                        var previousTechnicianId = record.TechnicianId;
                        var previousStatus = record.Status;
                        if (record.Status == "Assessing") record.AssessmentReconfirmationRequired = true;
                        record.TechnicianId = input.TechnicianId;
                        record.Status = "Assigned";
                        eventDetail = JsonSerializer.Serialize(new
                        {
                            previousTechnicianId,
                            technicianId = input.TechnicianId,
                            previousStatus,
                            reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim()
                        });
                    }
                    else if (op == "release")
                    {
                        if (!Staff(c)) throw new Rejected(403, "service_staff_required");
                        if (record.Status != "Assessed") throw new Rejected(409, "invalid_transition");
                        if (!Text(input.RecipientReference, 200) || !Text(input.ExternalApprovalReference, 200)) throw new Rejected(400, "external_reference_required");
                        var rma = await db.Set<RmaRecord>().SingleAsync(x => x.CaseId == id, c.RequestAborted);
                        rma.RecipientReference = input.RecipientReference; rma.ExternalApprovalReference = input.ExternalApprovalReference;
                        rma.ReleasedAt = DateTimeOffset.UtcNow; rma.ReleasedBy = Actor(c); record.Status = "Released";
                    }
                    else
                    {
                        if (!technical) throw new Rejected(403, "assigned_technician_required");
                        if (op == "start")
                        {
                            if (record.Status != "Assigned") throw new Rejected(409, "invalid_transition");
                            record.Status = "Assessing";
                        }
                        else if (op == "assessment")
                        {
                            if (record.Status != "Assessing") throw new Rejected(409, "invalid_transition");
                            if (!Text(input.Findings) || !Text(input.Disposition, 200) || !Text(input.Evidence)) throw new Rejected(400, "invalid_assessment");
                            record.Findings = input.Findings!; record.Disposition = input.Disposition!; record.Evidence = input.Evidence!;
                            record.AssessmentReconfirmationRequired = false;
                        }
                        else
                        {
                            if (record.Status != "Assessing") throw new Rejected(409, "invalid_transition");
                            if (record.AssessmentReconfirmationRequired || !Text(record.Findings) || !Text(record.Disposition, 200) || !Text(record.Evidence)) throw new Rejected(409, "assessment_required");
                            record.Status = "Assessed";
                        }
                    }
                    record.Version++;
                    AddEvent(db, record, Actor(c), op, eventDetail ?? JsonSerializer.Serialize(input));
                    return await Dto(db, record, c.RequestAborted);
                });
            }).Produces<CaseDto>();
        }
    }
    private static void AddEvent(Database db, ProductServiceCase record, Guid actor, string action, string? detail) => db.Add(new ProductServiceEvent { CaseId = record.Id, ActorId = actor, Action = action, Status = record.Status, Detail = detail, At = DateTimeOffset.UtcNow });
    private sealed class Rejected(int status, string code) : Exception(code) { public int Status { get; } = status; }
    private static async Task<IResult> Execute(HttpContext c, Database db, string operation, object request, Func<Task<CaseDto>> mutate)
    {
        var key = c.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || InputText.HasNul(key)) return Error(400, "idempotency_key_required");
        var operationKey = "product-service/" + operation;
        var actor = Actor(c);
        var hash = SessionAuth.Hash(JsonSerializer.Serialize(request) + c.Request.Headers.IfMatch);
        await using var transaction = await db.Database.BeginTransactionAsync(c.RequestAborted);
        var lockId = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{actor}/{operationKey}/{key}")));
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", c.RequestAborted);
        if (operation != "create" && Guid.TryParse(operation.Split('/')[0], out var id) && !await Visible(db, c).AnyAsync(x => x.Id == id, c.RequestAborted)) return Error(404, "not_found");
        var prior = await db.Commands.SingleOrDefaultAsync(x => x.ActorId == actor && x.Operation == operationKey && x.Key == key, c.RequestAborted);
        if (prior is not null && prior.ExpiresAt > DateTimeOffset.UtcNow)
        {
            // A cached response never restores a permission removed since the original command.
            var action = operation.Split('/').Last();
            if (action == "assign" && !c.User.IsInRole("Supervisor")) return Error(403, "supervisor_required");
            if (action == "release" && !Staff(c)) return Error(403, "service_staff_required");
            if (action is "start" or "assessment" or "complete" &&
                (!c.User.IsInRole("Technician") || !await db.Set<ProductServiceCase>().AnyAsync(x => x.Id == Guid.Parse(operation.Split('/')[0]) && x.TechnicianId == actor, c.RequestAborted)))
                return Error(403, "assigned_technician_required");
            if (prior.RequestHash != hash) return Error(409, "idempotency_mismatch");
            c.Response.Headers.ETag = $"\"{prior.Version}\"";
            return Results.Content(prior.Response, "application/json", statusCode: operation == "create" ? 201 : 200);
        }
        if (prior is not null) db.Commands.Remove(prior);
        try
        {
            var result = await mutate();
            var response = JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            db.Commands.Add(new CommandResult { ActorId = actor, Operation = operationKey, Key = key, RequestHash = hash, Response = response, Version = result.Case.Version, ExpiresAt = DateTimeOffset.UtcNow.AddHours(24) });
            await db.SaveChangesAsync(c.RequestAborted); await transaction.CommitAsync(c.RequestAborted);
            c.Response.Headers.ETag = $"\"{result.Case.Version}\"";
            return Results.Content(response, "application/json", statusCode: operation == "create" ? 201 : 200);
        }
        catch (Rejected e) { return Error(e.Status, e.Message); }
        catch (DbUpdateConcurrencyException) { return Error(412, "stale_version"); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" }) { return Error(409, "conflict"); }
    }
}
