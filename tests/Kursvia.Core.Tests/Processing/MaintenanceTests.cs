using Kursvia.Core.Abstractions;
using Kursvia.Core.Packages;
using Kursvia.Core.Processing;
using Kursvia.Core.Tests.Fakes;
using NSubstitute;

namespace Kursvia.Core.Tests.Processing;

/// <summary>UPL-007 (abandoned uploads removed after 24 hours) and PIP-015 / PIP-020 (weekly rescans; a hit takes the label offline).</summary>
public sealed class MaintenanceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    private readonly InMemoryPackageStore _store = new();
    private readonly MemoryQuarantine _quarantine = new();
    private readonly MemoryContentStore _content = new();
    private readonly IVirusScanner _scanner = Substitute.For<IVirusScanner>();
    private readonly FixedClock _clock = new(Now);
    private readonly string _files = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_files))
        {
            Directory.Delete(_files, recursive: true);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PackageVersion Uploading(DateTimeOffset startedAt, Package package)
    {
        var v = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 8, 4, startedAt);
        _store.Add(v);
        _quarantine.Uploads[v.Id] = new MemoryStream();
        return v;
    }

    private Package NewPackage()
    {
        var p = Package.Create(Guid.NewGuid(), Guid.NewGuid(), "Course", Now);
        _store.Add(p);
        return p;
    }

    private PackageVersion Ready(DateTimeOffset scannedAt, byte labelByte)
    {
        var package = NewPackage();
        var v = PackageVersion.StartUpload(Guid.NewGuid(), package.Id, "c.zip", 4, 4, scannedAt);
        v.RecordChunk(0, 4);
        v.MarkQueued(scannedAt);
        v.StartProcessing();
        var label = ContentLabel.New(new FixedRandom(labelByte));
        v.Publish(label, ScormVersion.Scorm12, "index.html", 10, scannedAt);
        _store.Add(v);
        var dir = Path.Combine(_files, label.Value);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "index.html"), "<p>hi</p>");
        File.WriteAllText(Path.Combine(dir, "user.js"), "var a;");
        _content.Live[label.Value] = [("index.html", Path.Combine(dir, "index.html")), ("story_content/user.js", Path.Combine(dir, "user.js"))];
        return v;
    }

    [Fact]
    public async Task Uploads_left_unfinished_for_a_day_are_removed_with_their_files()
    {
        var package = NewPackage();
        var old = Uploading(Now.AddHours(-25), package);
        var recent = Uploading(Now.AddHours(-23), NewPackage());

        var removed = await new UploadJanitor(_store, _store, _quarantine, _clock).RemoveAbandonedAsync(Ct);

        Assert.Equal(1, removed);
        Assert.DoesNotContain(old, _store.Versions);
        Assert.DoesNotContain(package, _store.Packages);
        Assert.False(_quarantine.Uploads.ContainsKey(old.Id));
        Assert.Contains(recent, _store.Versions);
    }

    [Fact]
    public async Task A_clean_rescan_records_the_time()
    {
        var v = Ready(Now.AddDays(-8), 0x01);
        _scanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(ScanResult.Clean);

        var report = await new Rescanner(_store, _store, _content, _scanner, _clock).RescanDueAsync(10, Ct);

        Assert.Equal(1, report.Scanned);
        Assert.Equal(Now, v.LastScannedAt);
        Assert.Equal(PackageState.Ready, v.State);
        await _scanner.Received(2).ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Versions_scanned_within_the_week_are_left_alone()
    {
        Ready(Now.AddDays(-6), 0x02);

        var report = await new Rescanner(_store, _store, _content, _scanner, _clock).RescanDueAsync(10, Ct);

        Assert.Equal(0, report.Scanned);
        await _scanner.DidNotReceive().ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_rescan_hit_takes_the_label_offline_and_disables_the_version_naming_the_file()
    {
        var v = Ready(Now.AddDays(-8), 0x03);
        _scanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(ScanResult.Clean, new ScanResult.Infected("Js.Trojan.New"));

        var report = await new Rescanner(_store, _store, _content, _scanner, _clock).RescanDueAsync(10, Ct);

        Assert.Equal(1, report.Disabled);
        Assert.Equal(PackageState.Disabled, v.State);
        Assert.Contains("story_content/user.js", v.StatusReason, StringComparison.Ordinal);
        Assert.Contains("Js.Trojan.New", v.StatusReason, StringComparison.Ordinal);
        Assert.Contains(v.Label!.Value.Value, _content.Suspended);
        Assert.False(_content.Exists(v.Label.Value));
    }

    [Fact]
    public async Task An_unreachable_scanner_leaves_versions_as_they_are_and_stops_the_run()
    {
        var a = Ready(Now.AddDays(-8), 0x04);
        Ready(Now.AddDays(-9), 0x05);
        _scanner.ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>()).Returns(new ScanResult.Failed("down"));

        var report = await new Rescanner(_store, _store, _content, _scanner, _clock).RescanDueAsync(10, Ct);

        Assert.Equal(0, report.Scanned);
        Assert.True(report.Deferred);
        Assert.Equal(PackageState.Ready, a.State);
        Assert.Equal(Now.AddDays(-8), a.LastScannedAt);
        await _scanner.Received(1).ScanAsync(Arg.Any<Stream>(), Arg.Any<CancellationToken>());
    }
}
