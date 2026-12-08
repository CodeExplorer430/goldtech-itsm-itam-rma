using System.Data;
using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Assets;

public record ReportAsset(Guid Id, string ServiceTag, string Description, string Specifications, string Condition,
    string Location, Guid? CustodianId, Guid? TechnicianId);
public record ReportCoverage(string Mode, int Limit, Guid? ComponentAfter, long InspectionAfter, long ChangeAfter);
public record PhysicalReportFields(string TechnicianSignature, string RequesterSignature, string Approval);
public record AssetTechnicalReport(ReportAsset Asset, long SourceAssetVersion, DateTimeOffset GeneratedAt,
    ReportCoverage Coverage, ComponentPage CurrentComponents, InspectionPage Inspections,
    ComponentChangePage ComponentChanges, PhysicalReportFields PhysicalFields);

public static class TechnicalReportEndpoints
{
    public static void MapAssetTechnicalReport(this WebApplication app)
    {
        app.MapGet("/api/v1/assets/{id:guid}/technical-report", async (Guid id, Database db, HttpContext c,
            int? limit, Guid? componentAfter, long? inspectionAfter, long? changeAfter) =>
        {
            var size = limit ?? 25;
            if (size is < 1 or > 100 || inspectionAfter < 0 || changeAfter < 0) return AssetEndpoints.Error(400, "invalid_page");
            await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, c.RequestAborted);
            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", c.RequestAborted);
            var asset = await AssetEndpoints.Visible(db, c).AsNoTracking().TagWith("AssetTechnicalReportSnapshot")
                .SingleOrDefaultAsync(a => a.Id == id, c.RequestAborted);
            if (asset is null) return AssetEndpoints.Error(404, "not_found");
            var version = $"\"{asset.Version}\"";
            if (c.Request.Headers.ContainsKey("If-Match") && c.Request.Headers.IfMatch != version)
                return AssetEndpoints.Error(412, "stale_version");
            var installations = db.Set<ComponentInstallation>().AsNoTracking().Where(i => i.AssetId == id && i.RemovedAt == null);
            if (componentAfter.HasValue) installations = installations.Where(i => i.Id.CompareTo(componentAfter.Value) > 0);
            var components = await installations.Join(db.Set<AssetComponent>().AsNoTracking(), i => i.ComponentId, p => p.Id,
                (i, p) => new { Installation = i, Component = p }).OrderBy(x => x.Installation.Id).Take(size + 1)
                .Select(x => new InstalledComponentView(x.Installation.Id, x.Component.Id, x.Component.Category,
                    x.Component.SerialNumber, x.Installation.Slot, x.Installation.InstalledBy, x.Installation.InstalledAt))
                .ToListAsync(c.RequestAborted);
            var inspections = await db.Set<AssetInspection>().AsNoTracking().Where(x => x.AssetId == id && x.Id > (inspectionAfter ?? 0))
                .OrderBy(x => x.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            var changes = await db.Set<ComponentChange>().AsNoTracking().Where(x => x.AssetId == id && x.Id > (changeAfter ?? 0))
                .OrderBy(x => x.Id).Take(size + 1).ToListAsync(c.RequestAborted);
            var report = new AssetTechnicalReport(new ReportAsset(asset.Id, asset.ServiceTag, asset.Description, asset.Specifications,
                asset.Condition, asset.Location, asset.CustodianId, asset.TechnicianId), asset.Version, DateTimeOffset.UtcNow,
                new ReportCoverage("bounded_snapshot_page", size, componentAfter, inspectionAfter ?? 0, changeAfter ?? 0),
                new ComponentPage(components.Take(size).ToList(), components.Count > size ? components[size - 1].InstallationId : null),
                new InspectionPage(inspections.Take(size).ToList(), inspections.Count > size ? inspections[size - 1].Id : null),
                new ComponentChangePage(changes.Take(size).ToList(), changes.Count > size ? changes[size - 1].Id : null),
                new PhysicalReportFields("", "", ""));
            await snapshot.CommitAsync(c.RequestAborted);
            c.Response.Headers.ETag = version;
            return Results.Ok(report);
        }).WithTags("Asset technical reports").RequireAuthorization().Produces<AssetTechnicalReport>();
    }
}
