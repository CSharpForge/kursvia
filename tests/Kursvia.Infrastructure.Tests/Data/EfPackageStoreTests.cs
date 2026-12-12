using Kursvia.Core.Packages;
using Kursvia.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;

namespace Kursvia.Infrastructure.Tests.Data;

/// <summary>One SQL Server for the class; each test gets its own database, created by the real migrations.</summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    public MsSqlContainer Container { get; } = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public async Task<string> NewDatabaseAsync()
    {
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(Container.GetConnectionString())
        {
            InitialCatalog = "kursvia_" + Guid.NewGuid().ToString("N"),
        };
        await using var db = new KursviaDbContext(new DbContextOptionsBuilder<KursviaDbContext>().UseSqlServer(builder.ConnectionString).Options);
        await db.Database.MigrateAsync();
        return builder.ConnectionString;
    }

    public async ValueTask InitializeAsync() => await Container.StartAsync();

    public async ValueTask DisposeAsync() => await Container.DisposeAsync();
}

/// <summary>
/// The EF Core store against real SQL Server: round trips, owner scoping (UPL-012), usage (QTA-002), the worklist
/// queries, and that two workers never claim the same version (PIP-018).
/// </summary>
[Trait("Category", "Docker")]
public sealed class EfPackageStoreTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static KursviaDbContext Db(string connection) =>
        new(new DbContextOptionsBuilder<KursviaDbContext>().UseSqlServer(connection).Options);

    private static (Package Package, PackageVersion Version) NewUpload(Guid owner, long size = 8, DateTimeOffset? at = null)
    {
        var package = Package.Create(Guid.NewGuid(), owner, "Forklift basics", at ?? Now);
        var version = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "forklift.zip", size, 4, at ?? Now);
        return (package, version);
    }

    private static PackageVersion Queue(PackageVersion v, DateTimeOffset at)
    {
        while (!v.IsUploadComplete)
        {
            v.RecordChunk(v.ChunksReceived, v.ExpectedChunkLength(v.ChunksReceived));
        }

        v.MarkQueued(at);
        return v;
    }

    private static async Task Save(string connection, params object[] items)
    {
        await using var db = Db(connection);
        var store = new EfPackageStore(db);
        foreach (var item in items)
        {
            switch (item)
            {
                case Package p: store.Add(p); break;
                case PackageVersion v: store.Add(v); break;
            }
        }

        await store.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task A_published_version_round_trips_with_every_field()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, version) = NewUpload(Owner);
        Queue(version, Now);
        version.StartProcessing();
        var label = ContentLabel.Parse("abcdefghijklmnopqrstuvwxyz");
        version.Publish(label, ScormVersion.Scorm2004Edition4, "index.html", 12_345, Now);
        package.MakeLive(version.Id);
        await Save(connection, package, version);

        await using var db = Db(connection);
        var store = new EfPackageStore(db);
        var read = await store.FindVersionAsync(Owner, version.Id, Ct);

        Assert.NotNull(read);
        Assert.Equal(PackageState.Ready, read.State);
        Assert.Equal(label, read.Label);
        Assert.Equal(ScormVersion.Scorm2004Edition4, read.ScormVersion);
        Assert.Equal(12_345, read.ExtractedBytes);
        Assert.Equal("index.html", read.LaunchHref);
        Assert.Equal("forklift.zip", read.OriginalFileName);
        Assert.Equal(2, read.ChunksReceived);
        Assert.Equal(version.Id, (await store.FindPackageAsync(Owner, package.Id, Ct))!.LiveVersionId);
    }

    [Fact]
    public async Task Another_owner_finds_neither_package_nor_version()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, version) = NewUpload(Owner);
        await Save(connection, package, version);

        await using var db = Db(connection);
        var store = new EfPackageStore(db);

        Assert.Null(await store.FindPackageAsync(Guid.NewGuid(), package.Id, Ct));
        Assert.Null(await store.FindVersionAsync(Guid.NewGuid(), version.Id, Ct));
    }

    [Fact]
    public async Task Usage_counts_published_sizes_reservations_packages_and_todays_uploads()
    {
        var connection = await sql.NewDatabaseAsync();
        var (p1, ready) = NewUpload(Owner);
        Queue(ready, Now).StartProcessing();
        ready.Publish(ContentLabel.Parse("aaaaaaaaaaaaaaaaaaaaaaaaaa"), ScormVersion.Scorm12, "index.html", 1_000, Now);
        var (p2, uploading) = NewUpload(Owner, size: 500);
        var (p3, rejected) = NewUpload(Owner, size: 300, at: Now.AddDays(-1));
        Queue(rejected, Now.AddDays(-1)).StartProcessing();
        rejected.Reject("not a course");
        var (other, othersVersion) = NewUpload(Guid.NewGuid(), size: 999);
        await Save(connection, p1, ready, p2, uploading, p3, rejected, other, othersVersion);

        await using var db = Db(connection);
        var usage = await new EfPackageStore(db).GetUsageAsync(Owner, Now, Ct);

        Assert.Equal(1_500, usage.StorageBytes);
        Assert.Equal(3, usage.Packages);
        Assert.Equal(2, usage.UploadsToday);
    }

    [Fact]
    public async Task The_oldest_due_version_is_claimed_and_not_due_ones_wait()
    {
        var connection = await sql.NewDatabaseAsync();
        var (pa, later) = NewUpload(Owner);
        var (pb, older) = NewUpload(Owner);
        var (pc, notDue) = NewUpload(Owner);
        await Save(connection, pa, Queue(later, Now.AddMinutes(-1)), pb, Queue(older, Now.AddMinutes(-5)), pc, Queue(notDue, Now.AddMinutes(5)));

        await using var db = Db(connection);
        var store = new EfPackageStore(db);

        Assert.Equal(older.Id, (await store.ClaimNextAsync(Now, Ct))!.Id);
        Assert.Equal(later.Id, (await store.ClaimNextAsync(Now, Ct))!.Id);
        Assert.Null(await store.ClaimNextAsync(Now, Ct));
    }

    [Fact]
    public async Task Two_workers_never_claim_the_same_version()
    {
        var connection = await sql.NewDatabaseAsync();
        var items = new List<object>();
        for (var i = 0; i < 6; i++)
        {
            var (p, v) = NewUpload(Owner);
            items.Add(p);
            items.Add(Queue(v, Now.AddSeconds(-i)));
        }

        await Save(connection, [.. items]);

        async Task<List<Guid>> Worker()
        {
            await using var db = Db(connection);
            var store = new EfPackageStore(db);
            var claimed = new List<Guid>();
            while (await store.ClaimNextAsync(Now, Ct) is { } v)
            {
                claimed.Add(v.Id);
            }

            return claimed;
        }

        var results = await Task.WhenAll(Worker(), Worker(), Worker());
        var all = results.SelectMany(r => r).ToList();

        Assert.Equal(6, all.Count);
        Assert.Equal(6, all.Distinct().Count());
    }

    [Fact]
    public async Task The_worklist_finds_interrupted_abandoned_and_rescan_due_versions()
    {
        var connection = await sql.NewDatabaseAsync();
        var (p1, interrupted) = NewUpload(Owner);
        Queue(interrupted, Now).StartProcessing();
        var (p2, abandoned) = NewUpload(Owner, at: Now.AddHours(-25));
        var (p3, fresh) = NewUpload(Owner, at: Now.AddHours(-1));
        var (p4, stale) = NewUpload(Owner, at: Now.AddDays(-10));
        Queue(stale, Now.AddDays(-10)).StartProcessing();
        stale.Publish(ContentLabel.Parse("bbbbbbbbbbbbbbbbbbbbbbbbbb"), ScormVersion.Scorm12, "index.html", 1, Now.AddDays(-10));
        await Save(connection, p1, interrupted, p2, abandoned, p3, fresh, p4, stale);

        await using var db = Db(connection);
        var store = new EfPackageStore(db);

        Assert.Equal([interrupted.Id], (await store.FindInterruptedAsync(Ct)).Select(v => v.Id));
        Assert.Equal([abandoned.Id], (await store.FindAbandonedUploadsAsync(Now.AddHours(-24), Ct)).Select(v => v.Id));
        Assert.Equal([stale.Id], (await store.FindDueForRescanAsync(Now.AddDays(-7), 10, Ct)).Select(v => v.Id));
    }

    [Fact]
    public async Task Removing_a_version_and_its_empty_package_works_in_one_save()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, version) = NewUpload(Owner);
        await Save(connection, package, version);

        await using (var db = Db(connection))
        {
            var store = new EfPackageStore(db);
            var v = (await store.FindVersionAsync(Owner, version.Id, Ct))!;
            Assert.Equal(1, await store.CountVersionsAsync(package.Id, Ct));
            store.Remove(v);
            store.Remove(await store.GetPackageAsync(package.Id, Ct));
            await store.SaveChangesAsync(Ct);
        }

        await using var check = Db(connection);
        Assert.Equal(0, await check.Packages.CountAsync(Ct));
        Assert.Equal(0, await check.PackageVersions.CountAsync(Ct));
    }
}
