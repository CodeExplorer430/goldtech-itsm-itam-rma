using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Goldtech.Api.Assets;

public sealed class AssetInspection
{
    public long Id { get; set; }
    public Guid AssetId { get; set; }
    public Guid ActorId { get; set; }
    public string Observation { get; set; } = "";
    public string ConditionObserved { get; set; } = "";
    public DateTimeOffset At { get; set; }
}
public sealed class AssetComponent
{
    public Guid Id { get; set; }
    public string Category { get; set; } = "";
    public string? SerialNumber { get; set; }
}
public sealed class ComponentInstallation
{
    public Guid Id { get; set; }
    public Guid AssetId { get; set; }
    public Guid ComponentId { get; set; }
    public string Slot { get; set; } = "";
    public Guid InstalledBy { get; set; }
    public DateTimeOffset InstalledAt { get; set; }
    public Guid? RemovedBy { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
    public long Version { get; set; } = 1;
}
public sealed class ComponentChange
{
    public long Id { get; set; }
    public Guid AssetId { get; set; }
    public Guid ActorId { get; set; }
    public Guid? RemovedInstallationId { get; set; }
    public Guid? InstalledInstallationId { get; set; }
    public string Notes { get; set; } = "";
    public DateTimeOffset At { get; set; }
}
public sealed class AssetInspectionConfiguration : IEntityTypeConfiguration<AssetInspection>
{
    public void Configure(EntityTypeBuilder<AssetInspection> b)
    {
        b.ToTable("AssetInspections"); b.Property(x => x.Observation).HasMaxLength(4000); b.Property(x => x.ConditionObserved).HasMaxLength(100);
        b.HasOne<InternalAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AssetId, x.Id });
    }
}
public sealed class AssetComponentConfiguration : IEntityTypeConfiguration<AssetComponent>
{
    public void Configure(EntityTypeBuilder<AssetComponent> b)
    {
        b.ToTable("AssetComponents"); b.Property(x => x.Category).HasMaxLength(100); b.Property(x => x.SerialNumber).HasMaxLength(200);
    }
}
public sealed class ComponentInstallationConfiguration : IEntityTypeConfiguration<ComponentInstallation>
{
    public void Configure(EntityTypeBuilder<ComponentInstallation> b)
    {
        b.ToTable("ComponentInstallations"); b.Property(x => x.Slot).HasMaxLength(100); b.Property(x => x.Version).IsConcurrencyToken();
        b.HasOne<InternalAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AssetComponent>().WithMany().HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.InstalledBy).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.RemovedBy).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.ComponentId).IsUnique().HasFilter("\"RemovedAt\" IS NULL");
        b.HasIndex(x => new { x.AssetId, x.Slot }).IsUnique().HasFilter("\"RemovedAt\" IS NULL");
    }
}
public sealed class ComponentChangeConfiguration : IEntityTypeConfiguration<ComponentChange>
{
    public void Configure(EntityTypeBuilder<ComponentChange> b)
    {
        b.ToTable("ComponentChanges"); b.Property(x => x.Notes).HasMaxLength(2000);
        b.HasOne<InternalAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ComponentInstallation>().WithMany().HasForeignKey(x => x.RemovedInstallationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ComponentInstallation>().WithMany().HasForeignKey(x => x.InstalledInstallationId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.AssetId, x.Id });
    }
}
