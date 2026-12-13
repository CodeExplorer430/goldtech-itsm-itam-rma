using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Goldtech.Api.ProductService;

public sealed class CustomerProduct
{
    public Guid Id { get; set; }
    public string CustomerReference { get; set; } = "";
    public string Model { get; set; } = "";
    public string SerialNumber { get; set; } = "";
}
public sealed class ProductServiceCase
{
    public Guid Id { get; set; }
    public long Number { get; set; }
    public Guid ProductId { get; set; }
    public Guid IntakeBy { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public Guid? TechnicianId { get; set; }
    public string Status { get; set; } = "Received";
    public string ReportedIssue { get; set; } = "";
    public string IntakeCondition { get; set; } = "";
    public string Findings { get; set; } = "";
    public string Disposition { get; set; } = "";
    public string Evidence { get; set; } = "";
    public bool AssessmentReconfirmationRequired { get; set; }
    public long Version { get; set; } = 1;
}
public sealed class RmaRecord
{
    public Guid Id { get; set; }
    public Guid CaseId { get; set; }
    public string Reference { get; set; } = "";
    public string? RecipientReference { get; set; }
    public string? ExternalApprovalReference { get; set; }
    public Guid? ReleasedBy { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}
public sealed class ProductServiceEvent
{
    public long Id { get; set; }
    public Guid CaseId { get; set; }
    public Guid ActorId { get; set; }
    public string Action { get; set; } = "";
    public string Status { get; set; } = "";
    public string? Detail { get; set; }
    public DateTimeOffset At { get; set; }
}
public sealed class ProductConfiguration : IEntityTypeConfiguration<CustomerProduct>
{
    public void Configure(EntityTypeBuilder<CustomerProduct> b)
    {
        b.ToTable("CustomerProducts");
        b.Property(x => x.CustomerReference).HasMaxLength(200);
        b.Property(x => x.Model).HasMaxLength(200);
        b.Property(x => x.SerialNumber).HasMaxLength(200);
    }
}
public sealed class CaseConfiguration : IEntityTypeConfiguration<ProductServiceCase>
{
    public void Configure(EntityTypeBuilder<ProductServiceCase> b)
    {
        b.ToTable("ProductServiceCases");
        b.HasIndex(x => x.Number).IsUnique();
        b.Property(x => x.Version).IsConcurrencyToken();
        b.Property(x => x.Status).HasMaxLength(20);
        b.Property(x => x.ReportedIssue).HasMaxLength(10000);
        b.Property(x => x.IntakeCondition).HasMaxLength(10000);
        b.Property(x => x.Findings).HasMaxLength(10000);
        b.Property(x => x.Evidence).HasMaxLength(10000);
        b.Property(x => x.Disposition).HasMaxLength(200);
        b.Property(x => x.AssessmentReconfirmationRequired).HasDefaultValue(false);
        b.HasOne<CustomerProduct>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.IntakeBy).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class RmaConfiguration : IEntityTypeConfiguration<RmaRecord>
{
    public void Configure(EntityTypeBuilder<RmaRecord> b)
    {
        b.ToTable("RmaRecords");
        b.HasIndex(x => x.CaseId).IsUnique();
        b.HasIndex(x => x.Reference).IsUnique();
        b.Property(x => x.Reference).HasMaxLength(40);
        b.Property(x => x.RecipientReference).HasMaxLength(200);
        b.Property(x => x.ExternalApprovalReference).HasMaxLength(200);
        b.HasOne<ProductServiceCase>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReleasedBy).OnDelete(DeleteBehavior.Restrict);
    }
}
public sealed class EventConfiguration : IEntityTypeConfiguration<ProductServiceEvent>
{
    public void Configure(EntityTypeBuilder<ProductServiceEvent> b)
    {
        b.ToTable("ProductServiceEvents");
        b.HasOne<ProductServiceCase>().WithMany().HasForeignKey(x => x.CaseId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
public record IntakeRequest(string CustomerReference, string Model, string SerialNumber, string ReportedIssue, string IntakeCondition);
public record ServiceCommand(Guid? TechnicianId = null, string? Findings = null, string? Disposition = null, string? Evidence = null, string? RecipientReference = null, string? ExternalApprovalReference = null, string? Reason = null);
public record CaseDto(ProductServiceCase Case, CustomerProduct Product, RmaRecord Rma);
public record CasePage(List<CaseDto> Items, long? NextCursor);
public record ServiceHistoryPage(List<ProductServiceEvent> Items, long? NextCursor);
public record ServiceReport(CaseDto Record, string PhysicalSignature, string ApprovalSignature, bool IsDraft);
