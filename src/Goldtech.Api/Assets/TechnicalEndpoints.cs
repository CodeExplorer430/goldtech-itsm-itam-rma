using System.Text.Json.Serialization;
using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Assets;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record InspectAsset(string Observation, string ConditionObserved);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record NewComponent(string Category, string? SerialNumber = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record ChangeComponent(string Notes, Guid? RemovedInstallationId = null, Guid? InstalledComponentId = null, NewComponent? NewComponent = null, string? Slot = null);
public record InspectionPage(List<AssetInspection> Items, long? NextCursor);
public record ComponentChangePage(List<ComponentChange> Items, long? NextCursor);
public record InstalledComponentView(Guid InstallationId, Guid ComponentId, string Category, string? SerialNumber, string Slot, Guid InstalledBy, DateTimeOffset InstalledAt);
public record ComponentPage(List<InstalledComponentView> Items, Guid? NextCursor);

public static class TechnicalEndpoints
{
    public static void MapAssetTechnicalEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/assets").WithTags("Asset technical history").RequireAuthorization();
        group.MapPost("/{id:guid}/inspections", async (Guid id, InspectAsset input, Database db, HttpContext c) =>
        {
            if (string.IsNullOrWhiteSpace(input.Observation) || input.Observation.Length > 4000 || string.IsNullOrWhiteSpace(input.ConditionObserved) || input.ConditionObserved.Length > 100) return AssetEndpoints.Error(400, "invalid_inspection");
            if (!await IsTechnician(db, c, id)) return await Denied(db, c, id);
            return await AssetEndpoints.Execute(db, c, $"asset/{id}/inspection", input, id, async () =>
            {
                var asset = await TechnicalAsset(db, c, id);
                var inspection = new AssetInspection { AssetId = id, ActorId = AssetEndpoints.Actor(c), Observation = input.Observation, ConditionObserved = input.ConditionObserved, At = DateTimeOffset.UtcNow };
                asset.Version++; db.Add(inspection);
                await db.SaveChangesAsync(c.RequestAborted);
                AssetEndpoints.History(db, c, asset, "inspection", null, null, $"inspection:{inspection.Id}");
                return asset;
            });
        }).Produces<AssetView>();
        group.MapGet("/{id:guid}/inspections", async (Guid id, Database db, HttpContext c, long? after, int? limit) =>
        {
            if (!await AssetEndpoints.Visible(db, c).AnyAsync(a => a.Id == id, c.RequestAborted)) return AssetEndpoints.Error(404, "not_found");
            var size = limit ?? 25; if (size is < 1 or > 100 || after < 0) return AssetEndpoints.Error(400, "invalid_page");
            var rows = await db.Set<AssetInspection>().Where(x => x.AssetId == id && x.Id > (after ?? 0)).OrderBy(x => x.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            return Results.Ok(new InspectionPage(rows.Take(size).ToList(), rows.Count > size ? rows[size - 1].Id : null));
        }).Produces<InspectionPage>();
        group.MapPost("/{id:guid}/component-changes", async (Guid id, ChangeComponent input, Database db, HttpContext c) =>
        {
            var install = input.InstalledComponentId.HasValue || input.NewComponent is not null;
            if (string.IsNullOrWhiteSpace(input.Notes) || input.Notes.Length > 2000 || (!input.RemovedInstallationId.HasValue && !install) || (input.InstalledComponentId.HasValue && input.NewComponent is not null) || (install && (string.IsNullOrWhiteSpace(input.Slot) || input.Slot.Length > 100)) || (input.NewComponent is not null && (string.IsNullOrWhiteSpace(input.NewComponent.Category) || input.NewComponent.Category.Length > 100 || input.NewComponent.SerialNumber?.Length > 200))) return AssetEndpoints.Error(400, "invalid_component_change");
            if (!await IsTechnician(db, c, id)) return await Denied(db, c, id);
            return await AssetEndpoints.Execute(db, c, $"asset/{id}/component-change", input, id, async () =>
            {
                var asset = await TechnicalAsset(db, c, id); var actor = AssetEndpoints.Actor(c); var at = DateTimeOffset.UtcNow;
                ComponentInstallation? removed = null;
                if (input.RemovedInstallationId.HasValue)
                {
                    removed = await db.Set<ComponentInstallation>().SingleOrDefaultAsync(i => i.Id == input.RemovedInstallationId && i.AssetId == id && i.RemovedAt == null, c.RequestAborted) ?? throw new AssetEndpoints.AssetError(404, "installation_not_found");
                }
                ComponentInstallation? added = null;
                if (install)
                {
                    var slot = input.Slot!.Trim().ToUpperInvariant();
                    if (await db.Set<ComponentInstallation>().AnyAsync(i => i.AssetId == id && i.Slot == slot && i.RemovedAt == null && i.Id != input.RemovedInstallationId, c.RequestAborted)) throw new AssetEndpoints.AssetError(409, "occupied_slot");
                    AssetComponent component;
                    if (input.NewComponent is not null)
                    {
                        component = new AssetComponent { Id = Guid.NewGuid(), Category = input.NewComponent.Category, SerialNumber = input.NewComponent.SerialNumber }; db.Add(component);
                    }
                    else component = await db.Set<AssetComponent>().SingleOrDefaultAsync(x => x.Id == input.InstalledComponentId, c.RequestAborted) ?? throw new AssetEndpoints.AssetError(404, "component_not_found");
                    var permittedAssets = AssetEndpoints.Visible(db, c).Select(a => a.Id);
                    if (input.InstalledComponentId.HasValue && !await db.Set<ComponentInstallation>().AnyAsync(i => i.ComponentId == component.Id && permittedAssets.Contains(i.AssetId), c.RequestAborted)) throw new AssetEndpoints.AssetError(404, "component_not_found");
                    if (await db.Set<ComponentInstallation>().AnyAsync(i => i.ComponentId == component.Id && i.RemovedAt == null && i.Id != input.RemovedInstallationId, c.RequestAborted)) throw new AssetEndpoints.AssetError(409, "component_already_installed");
                    added = new ComponentInstallation { Id = Guid.NewGuid(), AssetId = id, ComponentId = component.Id, Slot = slot, InstalledBy = actor, InstalledAt = at }; db.Add(added);
                }
                if (removed is not null) { removed.RemovedBy = actor; removed.RemovedAt = at; removed.Version++; }
                var change = new ComponentChange { AssetId = id, ActorId = actor, RemovedInstallationId = removed?.Id, InstalledInstallationId = added?.Id, Notes = input.Notes, At = at };
                db.Add(change); asset.Version++;
                // Flush removal before installing into a reused unique slot; transaction rollback covers both saves.
                if (removed is not null && added is not null)
                {
                    db.Entry(added).State = EntityState.Detached; db.Entry(change).State = EntityState.Detached;
                    await db.SaveChangesAsync(c.RequestAborted);
                    db.Add(added); db.Add(change);
                }
                await db.SaveChangesAsync(c.RequestAborted);
                AssetEndpoints.History(db, c, asset, "component_change", null, null, $"component_change:{change.Id}");
                return asset;
            });
        }).Produces<AssetView>();
        group.MapGet("/{id:guid}/components", async (Guid id, Database db, HttpContext c, Guid? after, int? limit) =>
        {
            if (!await AssetEndpoints.Visible(db, c).AnyAsync(a => a.Id == id, c.RequestAborted)) return AssetEndpoints.Error(404, "not_found");
            var size = limit ?? 25; if (size is < 1 or > 100) return AssetEndpoints.Error(400, "invalid_page");
            var query = db.Set<ComponentInstallation>().Where(i => i.AssetId == id && i.RemovedAt == null);
            if (after.HasValue) query = query.Where(i => i.Id.CompareTo(after.Value) > 0);
            var rows = await query.Join(db.Set<AssetComponent>(), i => i.ComponentId, p => p.Id, (i, p) => new { Installation = i, Component = p }).OrderBy(x => x.Installation.Id).Take(size + 1).Select(x => new InstalledComponentView(x.Installation.Id, x.Component.Id, x.Component.Category, x.Component.SerialNumber, x.Installation.Slot, x.Installation.InstalledBy, x.Installation.InstalledAt)).ToListAsync(c.RequestAborted);
            return Results.Ok(new ComponentPage(rows.Take(size).ToList(), rows.Count > size ? rows[size - 1].InstallationId : null));
        }).Produces<ComponentPage>();
        group.MapGet("/{id:guid}/component-changes", async (Guid id, Database db, HttpContext c, long? after, int? limit) =>
        {
            if (!await AssetEndpoints.Visible(db, c).AnyAsync(a => a.Id == id, c.RequestAborted)) return AssetEndpoints.Error(404, "not_found");
            var size = limit ?? 25; if (size is < 1 or > 100 || after < 0) return AssetEndpoints.Error(400, "invalid_page");
            var rows = await db.Set<ComponentChange>().Where(x => x.AssetId == id && x.Id > (after ?? 0)).OrderBy(x => x.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            return Results.Ok(new ComponentChangePage(rows.Take(size).ToList(), rows.Count > size ? rows[size - 1].Id : null));
        }).Produces<ComponentChangePage>();
    }
    private static Task<bool> IsTechnician(Database db, HttpContext c, Guid id) => db.Set<InternalAsset>().AnyAsync(a => a.Id == id && a.TechnicianId == AssetEndpoints.Actor(c) && c.User.IsInRole("Technician"), c.RequestAborted);
    private static async Task<IResult> Denied(Database db, HttpContext c, Guid id) => AssetEndpoints.Error(await AssetEndpoints.Visible(db, c).AnyAsync(a => a.Id == id, c.RequestAborted) ? 403 : 404, "technician_required");
    private static async Task<InternalAsset> TechnicalAsset(Database db, HttpContext c, Guid id)
    {
        var asset = await AssetEndpoints.Editable(db, c, id);
        if (!c.User.IsInRole("Technician") || asset.TechnicianId != AssetEndpoints.Actor(c)) throw new AssetEndpoints.AssetError(403, "technician_required");
        return asset;
    }
}
