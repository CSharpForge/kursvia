using Kursvia.Core.Embeds;
using Kursvia.Core.Packages;
using Kursvia.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Kursvia.Infrastructure.Tests.Data;

/// <summary>Embeds and attempts in SQL Server: EMB-001 (owner scoping), EMB-006 (attempts go with the embed), EMB-008, CNT-006 (who may frame a label).</summary>
[Trait("Category", "Docker")]
public sealed class EfEmbedStoreTests(SqlServerFixture sql) : IClassFixture<SqlServerFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static KursviaDbContext Db(string connection) => new(new DbContextOptionsBuilder<KursviaDbContext>().UseSqlServer(connection).Options);

    private static async Task<(Package Package, PackageVersion Version)> LivePackageAsync(string connection, string label)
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
        return (package, version);
    }

    private static async Task<Embed> SavedEmbedAsync(string connection, Guid packageId, params string[] sites)
    {
        var embed = Embed.Create(Guid.NewGuid(), packageId, "Intranet", AllowedSites.Parse(sites), Now);
        embed.RecordLaunch();
        await using var db = Db(connection);
        new EfEmbedStore(db).Add(embed);
        await db.SaveChangesAsync(Ct);
        return embed;
    }

    [Fact]
    public async Task An_embed_round_trips_and_is_found_only_by_its_owner()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, _) = await LivePackageAsync(connection, "aaaaaaaaaaaaaaaaaaaaaaaaaa");
        var embed = await SavedEmbedAsync(connection, package.Id, "https://intranet.example.com", "https://lms.example.edu");

        await using var db = Db(connection);
        var store = new EfEmbedStore(db);
        var read = await store.FindOwnedAsync(Owner, embed.Id, Ct);

        Assert.NotNull(read);
        Assert.Equal(["https://intranet.example.com", "https://lms.example.edu"], read.AllowedSites.Origins);
        Assert.Equal(1, read.LaunchCount);
        Assert.Equal("Intranet", read.Name);
        Assert.Null(await store.FindOwnedAsync(Guid.NewGuid(), embed.Id, Ct));
        Assert.NotNull(await store.FindAsync(embed.Id, Ct));
        Assert.Single(await store.ListForPackageAsync(package.Id, Ct));
    }

    [Fact]
    public async Task Attempts_round_trip_newest_first_and_go_with_their_embed()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, version) = await LivePackageAsync(connection, "bbbbbbbbbbbbbbbbbbbbbbbbbb");
        var embed = await SavedEmbedAsync(connection, package.Id, "https://a.example");
        await using (var db = Db(connection))
        {
            var store = new EfEmbedStore(db);
            var older = Attempt.Start(Guid.NewGuid(), embed.Id, version.Id, "a:AbCdEfGh12345678", Now);
            older.Record("""{"cmi":{"core":{"lesson_status":"passed","score":{"raw":"87.5"}}}}""", ScormVersion.Scorm12, Now);
            var newer = Attempt.Start(Guid.NewGuid(), embed.Id, version.Id, "u:employee-4711", Now);
            newer.Record("""{"cmi":{"core":{"lesson_status":"incomplete"}}}""", ScormVersion.Scorm12, Now.AddMinutes(5));
            store.Add(older);
            store.Add(newer);
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = Db(connection))
        {
            var store = new EfEmbedStore(db);
            var list = await store.ListForEmbedAsync(embed.Id, null, Ct);
            var found = await store.FindAsync(embed.Id, version.Id, "a:AbCdEfGh12345678", Ct);

            Assert.Equal(["u:employee-4711", "a:AbCdEfGh12345678"], list.Select(a => a.LearnerKey));
            Assert.Equal(87.5m, found!.Score);
            Assert.Equal("passed", found.Success);
            Assert.Single(await store.ListForEmbedAsync(embed.Id, 1, Ct));

            store.Remove((await store.FindAsync(embed.Id, Ct))!);
            await db.SaveChangesAsync(Ct);
        }

        await using var check = Db(connection);
        Assert.Equal(0, await check.Attempts.CountAsync(Ct));
    }

    [Fact]
    public async Task A_label_may_be_framed_by_every_site_of_its_packages_embeds()
    {
        var connection = await sql.NewDatabaseAsync();
        var (package, version) = await LivePackageAsync(connection, "cccccccccccccccccccccccccc");
        var (otherPackage, _) = await LivePackageAsync(connection, "dddddddddddddddddddddddddd");
        await SavedEmbedAsync(connection, package.Id, "https://a.example", "https://b.example");
        await SavedEmbedAsync(connection, package.Id, "https://b.example", "https://c.example");
        await SavedEmbedAsync(connection, otherPackage.Id, "https://other.example");

        await using var db = Db(connection);
        var origins = await new EfFramingReader(db).AllowedOriginsAsync(version.Label!.Value, Ct);
        var none = await new EfFramingReader(db).AllowedOriginsAsync(ContentLabel.Parse("eeeeeeeeeeeeeeeeeeeeeeeeee"), Ct);

        Assert.Equal(["https://a.example", "https://b.example", "https://c.example"], origins.Order(StringComparer.Ordinal));
        Assert.Empty(none);
    }
}
