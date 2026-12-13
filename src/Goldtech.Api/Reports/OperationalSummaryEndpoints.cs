using System.Data;
using System.Security.Claims;
using Goldtech.Api.Assets;
using Goldtech.Api.Data;
using Goldtech.Api.ProductService;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Reports;

public sealed record TicketSummarySection(
    string Scope,
    int Total,
    int Open,
    int Assigned,
    int InProgress,
    int Pending,
    int Resolved,
    int Closed,
    int? Unassigned);

public sealed record AssetSummarySection(
    string Scope,
    int? Total,
    int? Active,
    int? InRepair,
    int? Retired,
    int? AssignedToCustodian,
    int? AssignedToTechnician);

public sealed record RmaSummarySection(
    string Scope,
    int? Total,
    int? Received,
    int? Assigned,
    int? Assessing,
    int? Assessed,
    int? Released);

public sealed record OperationalSummary(
    DateTimeOffset GeneratedAt,
    TicketSummarySection Tickets,
    AssetSummarySection Assets,
    RmaSummarySection RmaCases);

public static class OperationalSummaryEndpoints
{
    public static void MapOperationalSummaryEndpoints(this WebApplication app)
    {
        app.MapGet("/api/v1/reports/operational-summary", async (HttpContext c, Database db, TimeProvider timeProvider) =>
        {
            var actor = Guid.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var isSupervisor = c.User.IsInRole("Supervisor");
            var isTechnician = c.User.IsInRole("Technician");
            var isAssetAdmin = c.User.IsInRole("AssetAdmin");
            var isServiceStaff = c.User.IsInRole("ServiceStaff");

            await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, c.RequestAborted);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", c.RequestAborted);

            var tickets = await QueryTicketsAsync(db, actor, isSupervisor, isTechnician, c.RequestAborted);
            var assets = await QueryAssetsAsync(db, isAssetAdmin || isSupervisor, c.RequestAborted);
            var rmaCases = await QueryRmaCasesAsync(db, actor, isServiceStaff || isSupervisor, isTechnician, c.RequestAborted);

            await snapshot.CommitAsync(c.RequestAborted);

            return Results.Ok(new OperationalSummary(timeProvider.GetUtcNow(), tickets, assets, rmaCases));
        })
        .WithTags("Operational reports")
        .WithDescription("Return bounded role-scoped operational counts aggregated directly in PostgreSQL. Restricted sections return scope=\"restricted\" with null counts rather than zeroes.")
        .RequireAuthorization()
        .Produces<OperationalSummary>();
    }

    private static async Task<TicketSummarySection> QueryTicketsAsync(
        Database db,
        Guid actor,
        bool isSupervisor,
        bool isTechnician,
        CancellationToken ct)
    {
        var scope = isSupervisor ? "company" : isTechnician ? "assigned" : "personal";
        var query = isSupervisor
            ? db.Tickets.AsNoTracking()
            : isTechnician
                ? db.Tickets.AsNoTracking().Where(t => t.RequesterId == actor || t.TechnicianId == actor)
                : db.Tickets.AsNoTracking().Where(t => t.RequesterId == actor);

        var counts = await query
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Open = g.Count(t => t.Status == "Open"),
                Assigned = g.Count(t => t.Status == "Assigned"),
                InProgress = g.Count(t => t.Status == "InProgress"),
                Pending = g.Count(t => t.PendingReason != null),
                Resolved = g.Count(t => t.Status == "Resolved"),
                Closed = g.Count(t => t.Status == "Closed"),
                Unassigned = g.Count(t => t.Status == "Open" && t.TechnicianId == null)
            })
            .SingleOrDefaultAsync(ct);

        int? unassigned = scope switch
        {
            "company" => counts?.Unassigned ?? 0,
            "assigned" => await db.Tickets.AsNoTracking().CountAsync(t => t.Status == "Open" && t.TechnicianId == null, ct),
            _ => null
        };

        return new TicketSummarySection(
            Scope: scope,
            Total: counts?.Total ?? 0,
            Open: counts?.Open ?? 0,
            Assigned: counts?.Assigned ?? 0,
            InProgress: counts?.InProgress ?? 0,
            Pending: counts?.Pending ?? 0,
            Resolved: counts?.Resolved ?? 0,
            Closed: counts?.Closed ?? 0,
            Unassigned: unassigned);
    }

    private static async Task<AssetSummarySection> QueryAssetsAsync(Database db, bool canViewCompanyAssets, CancellationToken ct)
    {
        if (!canViewCompanyAssets)
            return new AssetSummarySection("restricted", null, null, null, null, null, null);

        var counts = await db.Set<InternalAsset>().AsNoTracking()
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Retired = g.Count(a =>
                    EF.Functions.ILike(a.Condition, "%retire%") ||
                    EF.Functions.ILike(a.Condition, "%dispos%") ||
                    EF.Functions.ILike(a.Condition, "%condemn%") ||
                    EF.Functions.ILike(a.Condition, "%decommission%")),
                InRepair = g.Count(a =>
                    !(EF.Functions.ILike(a.Condition, "%retire%") ||
                      EF.Functions.ILike(a.Condition, "%dispos%") ||
                      EF.Functions.ILike(a.Condition, "%condemn%") ||
                      EF.Functions.ILike(a.Condition, "%decommission%")) &&
                    (EF.Functions.ILike(a.Condition, "%repair%") ||
                     EF.Functions.ILike(a.Condition, "%maintenance%") ||
                     EF.Functions.ILike(a.Condition, "%unservice%") ||
                     EF.Functions.ILike(a.Condition, "%non-service%") ||
                     EF.Functions.ILike(a.Condition, "%damag%") ||
                     EF.Functions.ILike(a.Condition, "%broken%") ||
                     EF.Functions.ILike(a.Condition, "%fault%") ||
                     EF.Functions.ILike(a.Condition, "%defect%"))),
                Active = g.Count(a =>
                    !(EF.Functions.ILike(a.Condition, "%retire%") ||
                      EF.Functions.ILike(a.Condition, "%dispos%") ||
                      EF.Functions.ILike(a.Condition, "%condemn%") ||
                      EF.Functions.ILike(a.Condition, "%decommission%") ||
                      EF.Functions.ILike(a.Condition, "%repair%") ||
                      EF.Functions.ILike(a.Condition, "%maintenance%") ||
                      EF.Functions.ILike(a.Condition, "%unservice%") ||
                      EF.Functions.ILike(a.Condition, "%non-service%") ||
                      EF.Functions.ILike(a.Condition, "%damag%") ||
                      EF.Functions.ILike(a.Condition, "%broken%") ||
                      EF.Functions.ILike(a.Condition, "%fault%") ||
                      EF.Functions.ILike(a.Condition, "%defect%") ||
                      EF.Functions.ILike(a.Condition, "%poor%")) &&
                    (EF.Functions.ILike(a.Condition, "%active%") ||
                     EF.Functions.ILike(a.Condition, "%good%") ||
                     EF.Functions.ILike(a.Condition, "%serviceable%") ||
                     EF.Functions.ILike(a.Condition, "%operational%") ||
                     EF.Functions.ILike(a.Condition, "%working%") ||
                     EF.Functions.ILike(a.Condition, "%new%") ||
                     EF.Functions.ILike(a.Condition, "%excellent%") ||
                     EF.Functions.ILike(a.Condition, "%fair%"))),
                AssignedToCustodian = g.Count(a => a.CustodianId != null),
                AssignedToTechnician = g.Count(a => a.TechnicianId != null)
            })
            .SingleOrDefaultAsync(ct);

        return new AssetSummarySection(
            Scope: "company",
            Total: counts?.Total ?? 0,
            Active: counts?.Active ?? 0,
            InRepair: counts?.InRepair ?? 0,
            Retired: counts?.Retired ?? 0,
            AssignedToCustodian: counts?.AssignedToCustodian ?? 0,
            AssignedToTechnician: counts?.AssignedToTechnician ?? 0);
    }

    private static async Task<RmaSummarySection> QueryRmaCasesAsync(
        Database db,
        Guid actor,
        bool canViewCompanyRma,
        bool isTechnician,
        CancellationToken ct)
    {
        if (!canViewCompanyRma && !isTechnician)
            return new RmaSummarySection("restricted", null, null, null, null, null, null);

        var scope = canViewCompanyRma ? "company" : "assigned";
        var query = canViewCompanyRma
            ? db.Set<ProductServiceCase>().AsNoTracking()
            : db.Set<ProductServiceCase>().AsNoTracking().Where(x => x.TechnicianId == actor);

        var counts = await query
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Received = g.Count(x => x.Status == "Received"),
                Assigned = g.Count(x => x.Status == "Assigned"),
                Assessing = g.Count(x => x.Status == "Assessing"),
                Assessed = g.Count(x => x.Status == "Assessed"),
                Released = g.Count(x => x.Status == "Released")
            })
            .SingleOrDefaultAsync(ct);

        return new RmaSummarySection(
            Scope: scope,
            Total: counts?.Total ?? 0,
            Received: counts?.Received ?? 0,
            Assigned: counts?.Assigned ?? 0,
            Assessing: counts?.Assessing ?? 0,
            Assessed: counts?.Assessed ?? 0,
            Released: counts?.Released ?? 0);
    }
}
