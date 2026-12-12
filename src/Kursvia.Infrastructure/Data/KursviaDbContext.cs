using Kursvia.Core.Packages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Kursvia.Infrastructure.Data;

public sealed class KursviaDbContext(DbContextOptions<KursviaDbContext> options) : DbContext(options)
{
    public DbSet<Package> Packages => Set<Package>();

    public DbSet<PackageVersion> PackageVersions => Set<PackageVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<Package>(p =>
        {
            p.HasKey(x => x.Id);
            p.Property(x => x.Id).ValueGeneratedNever();
            p.Property(x => x.Title).HasMaxLength(Package.MaxTitleLength).IsRequired();
            p.HasIndex(x => x.OwnerId);
        });

        modelBuilder.Entity<PackageVersion>(v =>
        {
            v.HasKey(x => x.Id);
            v.Property(x => x.Id).ValueGeneratedNever();
            v.HasOne<Package>().WithMany().HasForeignKey(x => x.PackageId).OnDelete(DeleteBehavior.Restrict);
            v.Property(x => x.State).HasConversion<string>().HasMaxLength(16);
            v.Property(x => x.ScormVersion).HasConversion<string>().HasMaxLength(24);
            v.Property(x => x.Label)
                .HasConversion(l => l!.Value.Value, s => ContentLabel.Parse(s))
                .HasMaxLength(ContentLabel.Length)
                .IsUnicode(false);
            v.Property(x => x.OriginalFileName).HasMaxLength(255).IsRequired();
            v.Property(x => x.StatusReason).HasMaxLength(1000);
            v.Property(x => x.FailedStep).HasMaxLength(64);
            v.Property(x => x.LaunchHref).HasMaxLength(2000);
            v.Ignore(x => x.ChunkCount);
            v.Ignore(x => x.IsUploadComplete);

            // Two workers saving the same claimed row: the second save fails instead of both processing it (PIP-018).
            v.Property<byte[]>("RowVersion").IsRowVersion();

            v.HasIndex(x => x.Label).IsUnique().HasFilter("[Label] IS NOT NULL");
            v.HasIndex(x => new { x.State, x.NextAttemptAt });
            v.HasIndex(x => new { x.State, x.LastScannedAt });
            v.HasIndex(x => new { x.State, x.CreatedAt });
            v.HasIndex(x => x.PackageId);
        });
    }
}

/// <summary>Lets <c>dotnet ef</c> build the model without the app; the connection string is never used to connect.</summary>
public sealed class DesignTimeKursviaDbContextFactory : IDesignTimeDbContextFactory<KursviaDbContext>
{
    public KursviaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<KursviaDbContext>().UseSqlServer("Server=design-time;Database=Kursvia").Options);
}
