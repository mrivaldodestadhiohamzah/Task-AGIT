using Microsoft.EntityFrameworkCore;

namespace AccessHub.Api;

public sealed class HubDbContext(DbContextOptions<HubDbContext> options) : DbContext(options)
{
    public DbSet<HubUser> Users => Set<HubUser>();
    public DbSet<HubApplication> Applications => Set<HubApplication>();
    public DbSet<AccessRequest> Requests => Set<AccessRequest>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder model) => ConfigureModel(model);

    internal static void ConfigureModel(ModelBuilder model)
    {
        var user = model.Entity<HubUser>();
        user.ToTable("users");
        user.HasKey(x => x.Id);
        user.Property(x => x.Id).ValueGeneratedNever();
        user.Property(x => x.Email).HasMaxLength(254).IsRequired();
        user.Property(x => x.Name).HasMaxLength(100).IsRequired();
        user.HasIndex(x => x.Email).IsUnique();
        user.HasOne<HubUser>().WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);

        var app = model.Entity<HubApplication>();
        app.ToTable("applications");
        app.HasKey(x => x.Id);
        app.Property(x => x.Id).ValueGeneratedNever();
        app.Property(x => x.Name).HasMaxLength(100).IsRequired();
        app.HasIndex(x => x.Name).IsUnique();
        app.HasOne<HubUser>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);

        var request = model.Entity<AccessRequest>();
        request.ToTable("access_requests", table =>
        {
            table.HasCheckConstraint("ck_request_version", "\"Version\" > 0");
            table.HasCheckConstraint("ck_request_environment", "\"Environment\" IN ('NonProduction','Production')");
            table.HasCheckConstraint("ck_request_level", "\"AccessLevel\" IN ('Read','Admin')");
            table.HasCheckConstraint("ck_request_status", "\"Status\" IN ('PendingManager','PendingOwner','Approved','Rejected')");
        });
        request.HasKey(x => x.Id);
        request.Property(x => x.Id).ValueGeneratedNever();
        request.HasIndex(x => x.ClientRequestId).IsUnique();
        request.Property(x => x.Environment).HasConversion<string>().HasMaxLength(20);
        request.Property(x => x.AccessLevel).HasConversion<string>().HasMaxLength(20);
        request.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        request.Property(x => x.Justification).HasMaxLength(2000).IsRequired();
        request.Property(x => x.PolicyVersion).HasMaxLength(20).IsRequired();
        request.Property(x => x.Version).IsConcurrencyToken();
        request.Ignore(x => x.IsHighRisk);
        request.HasOne<HubUser>().WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Restrict);
        request.HasOne<HubApplication>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Restrict);

        var audit = model.Entity<AuditEvent>();
        audit.ToTable("audit_events");
        audit.HasKey(x => x.Id);
        audit.Property(x => x.Action).HasMaxLength(20).IsRequired();
        audit.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(20);
        audit.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(20);
        audit.Property(x => x.Reason).HasMaxLength(1000);
        audit.HasOne<AccessRequest>().WithMany(x => x.Events).HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        audit.HasOne<HubUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
