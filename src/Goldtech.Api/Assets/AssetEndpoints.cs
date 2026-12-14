using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Goldtech.Api.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Goldtech.Api.Assets;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record RegisterAsset(string Description, string Specifications, string Condition, string Location);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record TransferCustody([property: JsonRequired] Guid? UserId, string? Note = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record AssignAssetTechnician([property: JsonRequired] Guid? TechnicianId, string? Note = null);
public record AssetView(Guid Id, string ServiceTag, string Description, string Specifications, string Condition,
    string Location, Guid? CustodianId, Guid? TechnicianId, long Version, DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QrToken);
public record AssetPage(List<AssetView> Items, Guid? NextCursor);
public record AssetHistoryPage(List<AssetHistory> Items, long? NextCursor);

public static class AssetEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static Guid Actor(HttpContext c) => Guid.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    internal static IQueryable<InternalAsset> Visible(Database db, HttpContext c) => c.User.IsInRole("AssetAdmin") || c.User.IsInRole("Supervisor")
        ? db.Set<InternalAsset>() : db.Set<InternalAsset>().Where(x => x.CustodianId == Actor(c) || (c.User.IsInRole("Technician") && x.TechnicianId == Actor(c)));
    private static AssetView View(InternalAsset a, HttpContext c) => new(a.Id, a.ServiceTag, a.Description, a.Specifications,
        a.Condition, a.Location, a.CustodianId, a.TechnicianId, a.Version, a.CreatedAt, c.User.IsInRole("AssetAdmin") ? a.QrToken : null);
    internal static IResult Error(int status, string code) => Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?> { ["code"] = code });
    public static void MapAssetEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/assets").WithTags("Internal assets").RequireAuthorization();
        group.MapGet("", async (Database db, HttpContext c, Guid? after, int? limit) =>
        {
            var size = limit ?? 25;
            if (size is < 1 or > 100) return Error(400, "invalid_page");
            var query = Visible(db, c);
            if (after.HasValue) query = query.Where(a => a.Id.CompareTo(after.Value) > 0);
            var rows = await query.OrderBy(a => a.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            return Results.Ok(new AssetPage(rows.Take(size).Select(a => View(a, c)).ToList(), rows.Count > size ? rows[size - 1].Id : null));
        }).Produces<AssetPage>();
        group.MapGet("/{id:guid}", async (Guid id, Database db, HttpContext c) =>
            Read(await Visible(db, c).SingleOrDefaultAsync(a => a.Id == id, c.RequestAborted), c)).Produces<AssetView>();
        group.MapGet("/qr/{token}", async (string token, Database db, HttpContext c) =>
        {
            if (token.Length != 64 || !token.All(Uri.IsHexDigit)) return Error(404, "not_found");
            return Read(await Visible(db, c).SingleOrDefaultAsync(a => a.QrToken == token.ToUpperInvariant(), c.RequestAborted), c);
        }).Produces<AssetView>();
        group.MapGet("/{id:guid}/history", async (Guid id, Database db, HttpContext c, long? after, int? limit) =>
        {
            if (!await Visible(db, c).AnyAsync(a => a.Id == id, c.RequestAborted)) return Error(404, "not_found");
            var size = limit ?? 25;
            if (size is < 1 or > 100 || after < 0) return Error(400, "invalid_page");
            var rows = await db.Set<AssetHistory>().Where(h => h.AssetId == id && h.Id > (after ?? 0)).OrderBy(h => h.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            return Results.Ok(new AssetHistoryPage(rows.Take(size).ToList(), rows.Count > size ? rows[size - 1].Id : null));
        }).Produces<AssetHistoryPage>();
        group.MapPost("", async (RegisterAsset input, Database db, HttpContext c) =>
        {
            if (string.IsNullOrWhiteSpace(input.Description) || input.Description.Length > 200 || input.Specifications is null || input.Specifications.Length > 10000 || string.IsNullOrWhiteSpace(input.Condition) || input.Condition.Length > 100 || string.IsNullOrWhiteSpace(input.Location) || input.Location.Length > 200 || InputText.HasAnyNul(input.Description, input.Specifications, input.Condition, input.Location)) return Error(400, "invalid_asset");
            return await Execute(db, c, "asset/create", input, null, async () =>
            {
                var sequence = await db.Database.SqlQueryRaw<long>("SELECT nextval('\"AssetServiceTags\"') AS \"Value\"").SingleAsync(c.RequestAborted);
                var asset = new InternalAsset { Id = Guid.NewGuid(), ServiceTag = $"GT-AST-{sequence:D6}", QrToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)), Description = input.Description, Specifications = input.Specifications, Condition = input.Condition, Location = input.Location, CreatedAt = DateTimeOffset.UtcNow };
                db.Add(asset); History(db, c, asset, "register", null, null, null);
                return asset;
            });
        }).RequireAuthorization(p => p.RequireRole("AssetAdmin")).Produces<AssetView>(201);
        group.MapPost("/{id:guid}/custody", async (Guid id, TransferCustody input, Database db, HttpContext c, TimeProvider clock) =>
        {
            if (input.Note?.Length > 2000 || InputText.HasNul(input.Note)) return Error(400, "invalid_note");
            return await Execute(db, c, $"asset/{id}/custody", input, id, async () =>
            {
                var asset = await Editable(db, c, id);
                var now = clock.GetUtcNow();
                if (input.UserId.HasValue && !await db.Users.AnyAsync(u => u.Id == input.UserId && u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now), c.RequestAborted)) throw new AssetError(400, "invalid_custodian");
                var previous = asset.CustodianId; asset.CustodianId = input.UserId; asset.Version++;
                History(db, c, asset, "custody", previous, input.UserId, input.Note); return asset;
            });
        }).RequireAuthorization(p => p.RequireRole("AssetAdmin")).Produces<AssetView>();
        group.MapPost("/{id:guid}/technician-assignment", async (Guid id, AssignAssetTechnician input, Database db, HttpContext c, TimeProvider clock) =>
        {
            if (input.Note?.Length > 2000 || InputText.HasNul(input.Note)) return Error(400, "invalid_note");
            return await Execute(db, c, $"asset/{id}/technician", input, id, async () =>
            {
                var asset = await Editable(db, c, id);
                var now = clock.GetUtcNow();
                if (input.TechnicianId.HasValue && !await db.UserRoles.AnyAsync(ur => ur.UserId == input.TechnicianId && db.Users.Any(u => u.Id == ur.UserId && u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now)) && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Technician"), c.RequestAborted)) throw new AssetError(400, "invalid_technician");
                var previous = asset.TechnicianId; asset.TechnicianId = input.TechnicianId; asset.Version++;
                History(db, c, asset, "technician_assignment", previous, input.TechnicianId, input.Note); return asset;
            });
        }).RequireAuthorization(p => p.RequireRole("Supervisor")).Produces<AssetView>();
    }
    private static IResult Read(InternalAsset? asset, HttpContext c)
    {
        if (asset is null) return Error(404, "not_found");
        c.Response.Headers.ETag = $"\"{asset.Version}\""; return Results.Ok(View(asset, c));
    }
    internal static async Task<InternalAsset> Editable(Database db, HttpContext c, Guid id)
    {
        var asset = await Visible(db, c).SingleOrDefaultAsync(a => a.Id == id, c.RequestAborted) ?? throw new AssetError(404, "not_found");
        if (!c.Request.Headers.ContainsKey("If-Match")) throw new AssetError(428, "precondition_required");
        if (c.Request.Headers.IfMatch != $"\"{asset.Version}\"") throw new AssetError(412, "stale_version");
        return asset;
    }
    internal static void History(Database db, HttpContext c, InternalAsset a, string action, Guid? previous, Guid? next, string? note) => db.Add(new AssetHistory { AssetId = a.Id, ActorId = Actor(c), Action = action, PreviousUserId = previous, NewUserId = next, Note = note, Version = a.Version, At = DateTimeOffset.UtcNow });
    internal sealed class AssetError(int status, string code) : Exception(code) { public int Status { get; } = status; }
    internal static async Task<IResult> Execute(Database db, HttpContext c, string operation, object input, Guid? id, Func<Task<InternalAsset>> mutate, Func<InternalAsset, IResult?>? authorize = null)
    {
        var key = c.Request.Headers["Idempotency-Key"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || InputText.HasNul(key)) return Error(400, "idempotency_key_required");
        var actor = Actor(c); var hash = SessionAuth.Hash(JsonSerializer.Serialize(input) + c.Request.Headers.IfMatch);
        await using var tx = await db.Database.BeginTransactionAsync(c.RequestAborted);
        var lockId = BitConverter.ToInt64(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{actor}/{operation}/{key}")));
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockId})", c.RequestAborted);
        if (id.HasValue)
        {
            var current = await Visible(db, c).AsNoTracking().SingleOrDefaultAsync(a => a.Id == id.Value, c.RequestAborted);
            if (current is null) return Error(404, "not_found");
            if (authorize?.Invoke(current) is { } denied) return denied;
        }
        var prior = await db.Commands.SingleOrDefaultAsync(r => r.ActorId == actor && r.Operation == operation && r.Key == key, c.RequestAborted);
        if (prior is not null && prior.ExpiresAt > DateTimeOffset.UtcNow)
        {
            if (prior.RequestHash != hash) return Error(409, "idempotency_mismatch");
            c.Response.Headers.ETag = $"\"{prior.Version}\"";
            var replay = JsonSerializer.Deserialize<AssetView>(prior.Response, Json)!;
            if (!c.User.IsInRole("AssetAdmin")) replay = replay with { QrToken = null };
            return Results.Content(JsonSerializer.Serialize(replay, Json), "application/json", statusCode: id.HasValue ? 200 : 201);
        }
        if (prior is not null) db.Remove(prior);
        try
        {
            var asset = await mutate(); var response = JsonSerializer.Serialize(View(asset, c), Json);
            db.Commands.Add(new CommandResult { ActorId = actor, Operation = operation, Key = key, RequestHash = hash, Response = response, Version = asset.Version, ExpiresAt = DateTimeOffset.UtcNow.AddHours(24) });
            await db.SaveChangesAsync(c.RequestAborted); await tx.CommitAsync(c.RequestAborted);
            c.Response.Headers.ETag = $"\"{asset.Version}\""; return Results.Content(response, "application/json", statusCode: id.HasValue ? 200 : 201);
        }
        catch (AssetError error) { return Error(error.Status, error.Message); }
        catch (DbUpdateConcurrencyException) { return Error(412, "stale_version"); }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: "23505" }) { return Error(409, "unique_conflict"); }
    }
}
