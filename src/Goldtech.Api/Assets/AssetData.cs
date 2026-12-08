using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Goldtech.Api.Assets;

public sealed class InternalAsset
{
    public Guid Id { get; set; }
    public string ServiceTag { get; set; } = "";
    public string QrToken { get; set; } = "";
    public string Description { get; set; } = "";
    public string Specifications { get; set; } = "";
    public string Condition { get; set; } = "";
    public string Location { get; set; } = "";
    public Guid? CustodianId { get; set; }
    public Guid? TechnicianId { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}
public sealed class AssetHistory
{
    public long Id { get; set; }
    public Guid AssetId { get; set; }
    public Guid ActorId { get; set; }
    public string Action { get; set; } = "";
    public Guid? PreviousUserId { get; set; }
    public Guid? NewUserId { get; set; }
    public string? Note { get; set; }
    public long Version { get; set; }
    public DateTimeOffset At { get; set; }
}
public sealed class AssetConfiguration : IEntityTypeConfiguration<InternalAsset>
{
    public void Configure(EntityTypeBuilder<InternalAsset> b)
    {
        b.ToTable("InternalAssets");
        b.HasIndex(x => x.ServiceTag).IsUnique();
        b.HasIndex(x => x.QrToken).IsUnique();
        b.Property(x => x.ServiceTag).HasMaxLength(32);
        b.Property(x => x.QrToken).HasMaxLength(64);
        b.Property(x => x.Description).HasMaxLength(200);
        b.Property(x => x.Specifications).HasMaxLength(10000);
        b.Property(x => x.Condition).HasMaxLength(100);
        b.Property(x => x.Location).HasMaxLength(200);
        b.Property(x => x.Version).IsConcurrencyToken();
        b.HasOne<User>().WithMany().HasForeignKey(x => x.CustodianId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class AssetHistoryConfiguration : IEntityTypeConfiguration<AssetHistory>
{
    public void Configure(EntityTypeBuilder<AssetHistory> b)
    {
        b.ToTable("AssetHistory");
        b.HasOne<InternalAsset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.PreviousUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.NewUserId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Note).HasMaxLength(2000);
        b.HasIndex(x => new { x.AssetId, x.Id });
    }
}
