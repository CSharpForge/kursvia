using Kursvia.Core.Dispatches;
using Kursvia.Core.Embeds;
using Kursvia.Core.Packages;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Kursvia.Infrastructure.Data;

public sealed class KursviaDbContext(DbContextOptions<KursviaDbContext> options) : DbContext(options)
{
    public DbSet<Package> Packages => Set<Package>();

    public DbSet<PackageVersion> PackageVersions => Set<PackageVersion>();

    public DbSet<Embed> Embeds => Set<Embed>();

    public DbSet<Attempt> Attempts => Set<Attempt>();

    public DbSet<Dispatch> Dispatches => Set<Dispatch>();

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

        modelBuilder.Entity<Embed>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.HasOne<Package>().WithMany().HasForeignKey(x => x.PackageId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Name).HasMaxLength(Embed.MaxNameLength);
            e.Property(x => x.AllowedSites)
                .HasConversion(s => s.ToString(), text => AllowedSites.Parse(text.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
                .HasMaxLength(6000)
                .IsUnicode(false)
                .IsRequired();
            e.HasIndex(x => x.PackageId);
        });

        modelBuilder.Entity<Attempt>(a =>
        {
            a.HasKey(x => x.Id);
            a.Property(x => x.Id).ValueGeneratedNever();
            a.HasOne<Embed>().WithMany().HasForeignKey(x => x.EmbedId).OnDelete(DeleteBehavior.Cascade);

            // No cascade from versions: SQL Server allows only one cascade path (package -> embed -> attempt).
            a.HasOne<PackageVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.NoAction);
            a.Property(x => x.LearnerKey).HasMaxLength(110).IsRequired();
            a.Property(x => x.CmiJson).IsRequired();
            a.Property(x => x.Completion).HasMaxLength(32).IsRequired();
            a.Property(x => x.Success).HasMaxLength(32).IsRequired();
            a.Property(x => x.Score).HasPrecision(12, 4);
            a.HasIndex(x => new { x.EmbedId, x.VersionId, x.LearnerKey }).IsUnique();
            a.HasIndex(x => new { x.EmbedId, x.UpdatedAt });
        });

        modelBuilder.Entity<Dispatch>(d =>
        {
            d.HasKey(x => x.Id);
            d.Property(x => x.Id).ValueGeneratedNever();
            d.HasOne<Package>().WithMany().HasForeignKey(x => x.PackageId).OnDelete(DeleteBehavior.Cascade);
            d.Property(x => x.Name).HasMaxLength(Dispatch.MaxNameLength);
            d.Property(x => x.AllowedOrigins)
                .HasConversion(s => s!.ToString(), text => AllowedSites.Parse(text.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
                .HasMaxLength(6000)
                .IsUnicode(false);
            d.HasIndex(x => x.PackageId);
        });
    }
}

/// <summary>Lets <c>dotnet ef</c> build the model without the app; the connection string is never used to connect.</summary>
public sealed class DesignTimeKursviaDbContextFactory : IDesignTimeDbContextFactory<KursviaDbContext>
{
    public KursviaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<KursviaDbContext>().UseSqlServer("Server=design-time;Database=Kursvia").Options);
}
