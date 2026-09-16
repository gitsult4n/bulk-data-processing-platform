using BulkDataProcessingPlatform.Api.Entities;
using Microsoft.EntityFrameworkCore;

namespace BulkDataProcessingPlatform.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<JobError> JobErrors => Set<JobError>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<User>(e =>
        {
            e.HasIndex(u => u.Username).IsUnique();
            e.Property(u => u.Username).HasMaxLength(15);
        });

        modelBuilder.Entity<Job>(e =>
        {
            e.HasIndex(j => j.BlobKey).IsUnique();
            e.HasIndex(j => new { j.Status, j.CreatedAt });
            e.HasIndex(j => new { j.OwnerId, j.CreatedAt });
            e.HasIndex(j => j.LockedUntil);
            e.HasOne<User>().WithMany().HasForeignKey(j => j.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(j => j.OriginalFileName).HasMaxLength(255);
            e.Property(j => j.BlobKey).HasMaxLength(64);
            e.Property(j => j.LockedBy).HasMaxLength(100);
        });

        modelBuilder.Entity<Customer>(e =>
        {
            e.HasIndex(c => new { c.JobId, c.RowNumber }).IsUnique();
            e.HasOne<Job>().WithMany().HasForeignKey(c => c.JobId).OnDelete(DeleteBehavior.Cascade);
            e.Property(c => c.Name).HasMaxLength(200);
            e.Property(c => c.Email).HasMaxLength(254);
            e.Property(c => c.PhoneNumber).HasMaxLength(20);
            e.Property(c => c.City).HasMaxLength(100);
        });

        modelBuilder.Entity<JobError>(e =>
        {
            e.HasIndex(x => new { x.JobId, x.RowNumber }).IsUnique();
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.RawLine).HasMaxLength(1000);
        });

        modelBuilder.Entity<AuditLog>(e =>
        {
            e.HasIndex(a => a.JobId);
            e.HasIndex(a => a.At);
            e.Property(a => a.ActorName).HasMaxLength(100);
            e.Property(a => a.Details).HasMaxLength(1000);
            e.Property(a => a.IpAddress).HasMaxLength(45);
        });
    }
}
