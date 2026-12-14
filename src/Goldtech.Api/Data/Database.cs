using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Data;

public sealed class User : IdentityUser<Guid>
{
    public bool Enabled { get; set; } = true;
    public string? DisplayName { get; set; }
    public string? Department { get; set; }
    public string? SupportedOrganization { get; set; }
    public string? Site { get; set; }
    public string AccessCategory { get; set; } = "Employee";
    public DateTimeOffset? AccessExpiresAt { get; set; }
    public bool PendingActivation { get; set; }
    public bool IsProtected { get; set; }
    public long AccountVersion { get; set; } = 1;

    public bool IsExpiredAt(DateTimeOffset now) => AccessExpiresAt is not null && AccessExpiresAt <= now;
    public bool IsActiveAt(DateTimeOffset now) => Enabled && !PendingActivation && !IsExpiredAt(now);
}
public sealed class Session
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string SecurityStamp { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ReauthenticatedAt { get; set; }
}
public sealed class AccountCredential
{
    public Guid Id { get; set; }
    public Guid TargetUserId { get; set; }
    public Guid IssuedByUserId { get; set; }
    public string Purpose { get; set; } = "";
    public string SecretHash { get; set; } = "";
    public string TargetSecurityStamp { get; set; } = "";
    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public int FailedAttempts { get; set; }
}
public sealed class Ticket
{
    public Guid Id { get; set; }
    public Guid RequesterId { get; set; }
    public Guid ReportedBy { get; set; }
    public Guid? TechnicianId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string SourceChannel { get; set; } = "Web";
    public string Status { get; set; } = "Open";
    public long Version { get; set; } = 1;
    public string Findings { get; set; } = "";
    public int WorkCycle { get; set; } = 1;
    public Guid? VerifiedDiagnosisId { get; set; }
    public string? EquipmentReference { get; set; }
    public string? Location { get; set; }
    public string? Department { get; set; }
    public string? PendingReason { get; set; }
    public string? PendingNote { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
public sealed class AuditEvent
{
    public long Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid ActorId { get; set; }
    public string Action { get; set; } = "";
    public string? Text { get; set; }
    public DateTimeOffset At { get; set; }
}
public sealed class Diagnosis
{
    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public int WorkCycle { get; set; }
    public Guid VerifiedBy { get; set; }
    public string Text { get; set; } = "";
    public string Evidence { get; set; } = "";
    public string CauseStatus { get; set; } = "LegacyUnknown";
    public string OutcomeStatus { get; set; } = "LegacyUnknown";
    [JsonIgnore]
    public bool ExplicitVerification { get; set; }
    public DateTimeOffset At { get; set; }
}
public sealed class SecurityEvent
{
    public long Id { get; set; }
    public Guid ActorId { get; set; }
    public Guid? TargetUserId { get; set; }
    public string Action { get; set; } = "";
    public string Result { get; set; } = "succeeded";
    public string? Detail { get; set; }
    public DateTimeOffset At { get; set; }
}
public sealed class CommandResult
{
    public long Id { get; set; }
    public Guid ActorId { get; set; }
    public string Operation { get; set; } = "";
    public string Key { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string Response { get; set; } = "";
    public long Version { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
public sealed class Database(DbContextOptions<Database> options) : IdentityDbContext<User, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<AcceptedDraftOrigin> DraftOrigins => Set<AcceptedDraftOrigin>();
    public DbSet<AccountCredential> AccountCredentials => Set<AccountCredential>();
    public DbSet<Diagnosis> Diagnoses => Set<Diagnosis>();
    public DbSet<SecurityEvent> SecurityEvents => Set<SecurityEvent>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<AuditEvent> Events => Set<AuditEvent>();
    public DbSet<CommandResult> Commands => Set<CommandResult>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.HasSequence<long>("product_service_number");
        b.ApplyConfigurationsFromAssembly(typeof(Database).Assembly);
        b.HasSequence<long>("AssetServiceTags").StartsAt(1);
        b.Entity<AcceptedDraftOrigin>().HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AcceptedDraftOrigin>().HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AcceptedDraftOrigin>().Property(x => x.Operation).HasMaxLength(40);
        b.Entity<AcceptedDraftOrigin>().Property(x => x.SourceText).HasMaxLength(4000);
        b.Entity<AcceptedDraftOrigin>().Property(x => x.AcceptedText).HasMaxLength(10000);
        b.Entity<User>().Property(x => x.DisplayName).HasMaxLength(120);
        b.Entity<User>().Property(x => x.Department).HasMaxLength(120);
        b.Entity<User>().Property(x => x.SupportedOrganization).HasMaxLength(120);
        b.Entity<User>().Property(x => x.Site).HasMaxLength(120);
        b.Entity<User>().Property(x => x.AccessCategory).HasMaxLength(32).HasDefaultValue("Employee");
        b.Entity<User>().Property(x => x.PendingActivation).HasDefaultValue(false);
        b.Entity<User>().Property(x => x.IsProtected).HasDefaultValue(false);
        b.Entity<User>().Property(x => x.AccountVersion).HasDefaultValue(1L).IsConcurrencyToken();
        b.Entity<AccountCredential>().Property(x => x.Purpose).HasMaxLength(32);
        b.Entity<AccountCredential>().Property(x => x.SecretHash).HasMaxLength(64);
        b.Entity<AccountCredential>().Property(x => x.TargetSecurityStamp).HasMaxLength(128);
        b.Entity<AccountCredential>().HasIndex(x => x.SecretHash).IsUnique();
        b.Entity<AccountCredential>().HasIndex(x => new { x.TargetUserId, x.Purpose });
        b.Entity<AccountCredential>().HasIndex(x => x.ExpiresAt);
        b.Entity<AccountCredential>().HasOne<User>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AccountCredential>().HasOne<User>().WithMany().HasForeignKey(x => x.IssuedByUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<SecurityEvent>().Property(x => x.Result).HasMaxLength(32).HasDefaultValue("succeeded");
        b.Entity<SecurityEvent>().Property(x => x.Detail).HasMaxLength(200);
        b.Entity<SecurityEvent>().HasIndex(x => new { x.TargetUserId, x.Id });
        b.Entity<SecurityEvent>().HasOne<User>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Diagnosis>().HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Diagnosis>().HasOne<User>().WithMany().HasForeignKey(x => x.VerifiedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Diagnosis>().Property(x => x.Text).HasMaxLength(10000);
        b.Entity<Diagnosis>().Property(x => x.Evidence).HasMaxLength(10000);
        b.Entity<Diagnosis>().Property(x => x.CauseStatus).HasMaxLength(32).HasDefaultValue("LegacyUnknown");
        b.Entity<Diagnosis>().Property(x => x.OutcomeStatus).HasMaxLength(32).HasDefaultValue("LegacyUnknown");
        b.Entity<Diagnosis>().Property(x => x.ExplicitVerification).HasDefaultValue(false);
        b.Entity<Ticket>().HasOne<Diagnosis>().WithMany().HasForeignKey(x => x.VerifiedDiagnosisId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ticket>().Property(x => x.WorkCycle).HasDefaultValue(1);
        b.Entity<Ticket>().Property(x => x.Findings).HasMaxLength(10000);
        b.Entity<Ticket>().Property(x => x.EquipmentReference).HasMaxLength(120);
        b.Entity<Ticket>().Property(x => x.Location).HasMaxLength(120);
        b.Entity<Ticket>().Property(x => x.Department).HasMaxLength(120);
        b.Entity<Ticket>().Property(x => x.PendingReason).HasMaxLength(40);
        b.Entity<Ticket>().Property(x => x.PendingNote).HasMaxLength(1000);
        b.Entity<Session>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<Session>().HasIndex(x => x.ExpiresAt);
        b.Entity<Session>().HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ticket>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<Ticket>().Property(x => x.Title).HasMaxLength(200);
        b.Entity<Ticket>().Property(x => x.Description).HasMaxLength(10000);
        b.Entity<Ticket>().HasIndex(x => x.CreatedAt);
        b.Entity<Ticket>().HasOne<User>().WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ticket>().HasOne<User>().WithMany().HasForeignKey(x => x.ReportedBy).OnDelete(DeleteBehavior.Restrict);
        b.Entity<Ticket>().HasOne<User>().WithMany().HasForeignKey(x => x.TechnicianId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AuditEvent>().HasOne<Ticket>().WithMany().HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AuditEvent>().HasOne<User>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AuditEvent>().HasIndex(x => new { x.TicketId, x.Action, x.Id });
        b.Entity<CommandResult>().HasIndex(x => new { x.ActorId, x.Operation, x.Key }).IsUnique();
        b.Entity<CommandResult>().HasIndex(x => x.ExpiresAt);
    }
    public override Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        if (ChangeTracker.Entries<AcceptedDraftOrigin>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Draft origin history is append-only.");
        if (ChangeTracker.Entries<Goldtech.Api.Assets.AssetInspection>().Any(x => x.State is EntityState.Modified or EntityState.Deleted) || ChangeTracker.Entries<Goldtech.Api.Assets.ComponentChange>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Technical history is append-only.");
        if (ChangeTracker.Entries<Goldtech.Api.ProductService.ProductServiceEvent>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Product service history is append-only.");
        if (ChangeTracker.Entries<Goldtech.Api.Assets.AssetHistory>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Asset history is append-only.");
        if (ChangeTracker.Entries<Diagnosis>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Diagnosis history is append-only.");
        if (ChangeTracker.Entries<SecurityEvent>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Security history is append-only.");
        if (ChangeTracker.Entries<AuditEvent>().Any(x => x.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Audit history is append-only.");
        return base.SaveChangesAsync(ct);
    }
}
