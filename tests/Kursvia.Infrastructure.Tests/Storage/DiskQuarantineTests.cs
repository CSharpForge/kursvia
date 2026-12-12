using Kursvia.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Tests.Storage;

/// <summary>UPL-004: uploads wait under the quarantine root in a directory named by the version id only; parts are capped.</summary>
public sealed class DiskQuarantineTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));
    private readonly DiskQuarantine _quarantine;
    private readonly DiskWorkArea _work;
    private readonly Guid _id = Guid.NewGuid();

    public DiskQuarantineTests()
    {
        _quarantine = new DiskQuarantine(Options.Create(new StorageOptions { QuarantineRoot = Path.Combine(_root, "quarantine"), WorkRoot = Path.Combine(_root, "work") }));
        _work = new DiskWorkArea(Options.Create(new StorageOptions { QuarantineRoot = Path.Combine(_root, "quarantine"), WorkRoot = Path.Combine(_root, "work") }));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parts_are_appended_in_order_and_finished_into_the_archive()
    {
        await _quarantine.CreateAsync(_id, Ct);

        Assert.Equal(4, await _quarantine.ReceiveChunkAsync(_id, new MemoryStream([0x50, 0x4B, 0x03, 0x04]), 4, Ct));
        await _quarantine.AcceptChunkAsync(_id, Ct);
        Assert.Equal(2, await _quarantine.ReceiveChunkAsync(_id, new MemoryStream([7, 8]), 2, Ct));
        await _quarantine.AcceptChunkAsync(_id, Ct);
        var header = await _quarantine.FinishAsync(_id, 4, Ct);

        Assert.Equal([0x50, 0x4B, 0x03, 0x04], header);
        Assert.Equal([0x50, 0x4B, 0x03, 0x04, 7, 8], await File.ReadAllBytesAsync(_quarantine.ArchivePath(_id), Ct));
    }

    [Fact]
    public async Task A_part_is_read_only_up_to_one_byte_past_its_limit()
    {
        await _quarantine.CreateAsync(_id, Ct);

        var received = await _quarantine.ReceiveChunkAsync(_id, new MemoryStream(new byte[10_000]), 100, Ct);

        Assert.Equal(101, received);
    }

    [Fact]
    public async Task A_discarded_part_leaves_the_upload_unchanged()
    {
        await _quarantine.CreateAsync(_id, Ct);
        await _quarantine.ReceiveChunkAsync(_id, new MemoryStream([1, 2, 3]), 4, Ct);

        await _quarantine.DiscardChunkAsync(_id, Ct);
        await _quarantine.ReceiveChunkAsync(_id, new MemoryStream([9]), 1, Ct);
        await _quarantine.AcceptChunkAsync(_id, Ct);
        await _quarantine.FinishAsync(_id, 4, Ct);

        Assert.Equal([9], await File.ReadAllBytesAsync(_quarantine.ArchivePath(_id), Ct));
    }

    [Fact]
    public async Task Paths_contain_the_version_id_and_nothing_from_the_customer()
    {
        await _quarantine.CreateAsync(_id, Ct);

        var path = _quarantine.ArchivePath(_id);

        Assert.StartsWith(Path.Combine(_root, "quarantine", _id.ToString("N")) + Path.DirectorySeparatorChar, path, StringComparison.Ordinal);
        Assert.Equal("upload.zip", Path.GetFileName(path));
    }

    [Fact]
    public async Task Deleting_removes_every_trace()
    {
        await _quarantine.CreateAsync(_id, Ct);
        await _quarantine.ReceiveChunkAsync(_id, new MemoryStream([1]), 1, Ct);

        await _quarantine.DeleteAsync(_id, Ct);
        await _quarantine.DeleteAsync(_id, Ct);

        Assert.False(Directory.Exists(Path.Combine(_root, "quarantine", _id.ToString("N"))));
    }

    [Fact]
    public void A_work_area_is_fresh_each_time_and_can_be_deleted()
    {
        var first = _work.Prepare(_id);
        File.WriteAllText(Path.Combine(first, "left-over.txt"), "x");

        var second = _work.Prepare(_id);

        Assert.Equal(first, second);
        Assert.Empty(Directory.EnumerateFileSystemEntries(second));
        _work.Delete(_id);
        Assert.False(Directory.Exists(second));
    }
}
