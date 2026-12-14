using Goldtech.Api.Data;
using Goldtech.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Identity;

public record DirectoryUser(Guid Id, string Username, string? DisplayName);
public record DirectoryPage(List<DirectoryUser> Items);

public static class DirectoryEndpoints
{
    private static IResult Error(int status, string code) =>
        Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?> { ["code"] = code });

    public static void MapDirectoryEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/directory").WithTags("Directory").RequireAuthorization();

        group.MapGet("/requesters", async (HttpContext c, Database db, TimeProvider clock, string? q, int? limit) =>
        {
            if (!c.User.IsInRole("Technician") && !c.User.IsInRole("Supervisor") && !c.User.IsInRole("AssetAdmin"))
                return Error(403, "directory_forbidden");
            return await SearchDirectory(db, clock.GetUtcNow(), c.RequestAborted, q, limit, techniciansOnly: false);
        }).Produces<DirectoryPage>().WithDescription("Search active enabled accounts for manual ticket intake and asset custody transfer. Requires Technician, Supervisor, or AssetAdmin role.");

        group.MapGet("/technicians", async (HttpContext c, Database db, TimeProvider clock, string? q, int? limit) =>
        {
            if (!c.User.IsInRole("Supervisor"))
                return Error(403, "directory_forbidden");
            return await SearchDirectory(db, clock.GetUtcNow(), c.RequestAborted, q, limit, techniciansOnly: true);
        }).Produces<DirectoryPage>().WithDescription("Search active enabled Technician accounts for assignment and handover. Requires Supervisor role.");
    }

    private static async Task<IResult> SearchDirectory(Database db, DateTimeOffset now, CancellationToken ct, string? q, int? limit, bool techniciansOnly)
    {
        var size = limit ?? 25;
        if (size < 1 || size > 25) return Error(400, "invalid_page");
        if (q is { Length: > 120 } || InputText.HasNul(q)) return Error(400, "invalid_query");

        var query = db.Users.AsNoTracking()
            .Where(u => u.Enabled && !u.PendingActivation && (u.AccessExpiresAt == null || u.AccessExpiresAt > now) && u.UserName != null);
        if (techniciansOnly)
        {
            query = query.Where(u => db.UserRoles.Any(ur =>
                ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Technician")));
        }

        var term = q?.Trim();
        if (!string.IsNullOrEmpty(term))
        {
            var escaped = term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var pattern = $"%{escaped}%";
            query = query.Where(u =>
                EF.Functions.ILike(u.UserName!, pattern, "\\") ||
                (u.DisplayName != null && EF.Functions.ILike(u.DisplayName, pattern, "\\")));
        }

        var items = await query
            .OrderBy(u => u.UserName)
            .ThenBy(u => u.Id)
            .Take(size)
            .Select(u => new DirectoryUser(u.Id, u.UserName!, u.DisplayName))
            .ToListAsync(ct);

        return Results.Ok(new DirectoryPage(items));
    }
}
