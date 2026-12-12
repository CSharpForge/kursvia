using Kursvia.Core.Dispatches;
using Kursvia.Core.Embeds;
using Kursvia.Core.Packages;
using Kursvia.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Kursvia.Infrastructure.Tests.Data;

/// <summary>Dispatches in SQL Server (DSP-001, DSP-007) and who may frame a label once dispatches exist (DSP-009, CNT-006).</summary>
[Trait("Category", "Docker")]
public sealed class EfDispatchStoreTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static KursviaDbContext Db(string connection) => new(new DbContextOptionsBuilder<KursviaDbContext>().UseSqlServer(connection).Options);

    private static async Task<(Package Package, ContentLabel Label)> LivePackageAsync(string connection, string label)
    {
        var package = Package.Create(Guid.NewGuid(), Owner, "Course", Now);
        var version = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 4, 4, Now);
        version.RecordChunk(0, 4);
        version.MarkQueued(Now);
        version.StartProcessing();
        version.Publish(ContentLabel.Parse(label), ScormVersion.Scorm12, "index.html", 10, Now);
        package.MakeLive(version.Id);
        await using var db = Db(connection);
        db.Packages.Add(package);
        db.PackageVersions.Add(version);
        await db.SaveChangesAsync(Ct);
        return (package, version.Label!.Value);
    }

    private static async Task<Dispatch> SavedAsync(string connection, Guid packageId, DispatchSettings settings)
    {
        var dispatch = Dispatch.Create(Guid.NewGuid(), packageId, settings, Now);
        await using var db = Db(connection);
        new EfDispatchStore(db).Add(dispatch);
        await db.SaveChangesAsync(Ct);
        return dispatch;
    }

    [Fact]
    public async Task A_dispatch_round_trips_and_is_found_only_by_its_owner()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, _) = await LivePackageAsync(connection, "aaaaaaaaaaaaaaaaaaaaaaaaaa");
        var saved = await SavedAsync(connection, package.Id, new DispatchSettings("Moodle", Now.AddDays(30), 500, ["https://lms.example.edu"], true));
        var open = await SavedAsync(connection, package.Id, new DispatchSettings(null, null, null, null, false));

        await using var db = Db(connection);
        var store = new EfDispatchStore(db);
        var read = await store.FindOwnedAsync(Owner, saved.Id, Ct);
        var readOpen = await store.FindAsync(open.Id, Ct);

        Assert.NotNull(read);
        Assert.Equal(("Moodle", Now.AddDays(30), 500, true), (read.Name, read.ExpiresAt, read.LaunchCap, read.Enabled));
        Assert.Equal(["https://lms.example.edu"], read.AllowedOrigins!.Origins);
        Assert.Null(readOpen!.AllowedOrigins);
        Assert.False(readOpen.Enabled);
        Assert.Null(await store.FindOwnedAsync(Guid.NewGuid(), saved.Id, Ct));
        Assert.Equal(2, (await store.ListForPackageAsync(package.Id, Ct)).Count);
    }

    [Fact]
    public async Task An_open_dispatch_lets_any_site_frame_the_label()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, label) = await LivePackageAsync(connection, "bbbbbbbbbbbbbbbbbbbbbbbbbb");
        await SavedAsync(connection, package.Id, new DispatchSettings(null, null, null, null, true));

        await using var db = Db(connection);
        Assert.Equal(["*"], await new EfFramingReader(db).AllowedOriginsAsync(label, Ct));
    }

    [Fact]
    public async Task Limited_dispatches_and_embeds_add_their_sites_and_switched_off_ones_nothing()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, label) = await LivePackageAsync(connection, "cccccccccccccccccccccccccc");
        await SavedAsync(connection, package.Id, new DispatchSettings(null, null, null, ["https://lms.example.edu"], true));
        await SavedAsync(connection, package.Id, new DispatchSettings(null, null, null, null, false));
        await using (var db = Db(connection))
        {
            db.Embeds.Add(Embed.Create(Guid.NewGuid(), package.Id, null, AllowedSites.Parse(["https://intranet.example.com"]), Now));
            await db.SaveChangesAsync(Ct);
        }

        await using var check = Db(connection);
        var origins = await new EfFramingReader(check).AllowedOriginsAsync(label, Ct);

        Assert.Equal(["https://intranet.example.com", "https://lms.example.edu"], origins.Order(StringComparer.Ordinal));
    }
}
