using Kursvia.Core.Packages;
using Kursvia.Core.Quotas;
using Kursvia.Core.Tests.Fakes;
using Kursvia.Core.Uploads;

namespace Kursvia.Core.Tests.Uploads;

/// <summary>
/// UPL-001..005, 007..009, 011, 012 at the service level: quotas up front, exact ordered chunks into quarantine,
/// zip check on completion, owner-scoped lookups.
/// </summary>
public class UploadServiceTests
{
    private const int Chunk = 4;
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Stranger = Guid.NewGuid();
    private static readonly byte[] ZipStart = [0x50, 0x4B, 0x03, 0x04];

    private readonly InMemoryPackageStore _store = new();
    private readonly MemoryQuarantine _quarantine = new();
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
    private readonly UploadService _service;

    public UploadServiceTests()
    {
        var limits = QuotaLimits.Default with { PackageBytes = 1_000, StorageBytes = 2_000 };
        _service = new UploadService(_store, _store, new QuotaPolicy(limits), _quarantine, _clock, new UploadOptions(Chunk));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MemoryStream Bytes(params byte[] data) => new(data);

    private async Task<UploadStatus> Started(long size = 6, Guid? packageId = null, string? title = "Forklift basics")
    {
        var outcome = await _service.StartAsync(Owner, new StartUploadRequest(title, "forklift.zip", size, packageId), Ct);
        Assert.Equal(UploadOutcomeKind.Ok, outcome.Kind);
        return outcome.Status!;
    }

    [Fact]
    public async Task Starting_creates_the_package_and_an_uploading_version_with_its_chunk_plan()
    {
        var status = await Started(size: 10);

        Assert.Equal(3, status.ChunkCount);
        Assert.Equal(Chunk, status.ChunkSize);
        Assert.Equal(PackageState.Uploading, status.State);
        var package = Assert.Single(_store.Packages);
        Assert.Equal("Forklift basics", package.Title);
        Assert.Equal(Owner, package.OwnerId);
        Assert.True(_quarantine.Uploads.ContainsKey(status.UploadId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bad\ttitle")]
    public async Task A_new_package_needs_a_valid_title(string? title)
    {
        var outcome = await _service.StartAsync(Owner, new StartUploadRequest(title, "a.zip", 6, null), Ct);

        Assert.Equal(UploadOutcomeKind.Invalid, outcome.Kind);
        Assert.Empty(_store.Packages);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    public async Task The_size_must_be_positive(long size)
    {
        var outcome = await _service.StartAsync(Owner, new StartUploadRequest("Course", "a.zip", size, null), Ct);

        Assert.Equal(UploadOutcomeKind.Invalid, outcome.Kind);
    }

    [Fact]
    public async Task Quotas_are_checked_before_anything_is_created()
    {
        var outcome = await _service.StartAsync(Owner, new StartUploadRequest("Course", "a.zip", 1_001, null), Ct);

        Assert.Equal(UploadOutcomeKind.LimitReached, outcome.Kind);
        Assert.Contains("at most", outcome.Message, StringComparison.Ordinal);
        Assert.Empty(_store.Packages);
        Assert.Empty(_quarantine.Uploads);
    }

    [Fact]
    public async Task Storage_reserved_by_uploads_in_progress_counts()
    {
        await Started(size: 1_000);
        await Started(size: 900);

        var outcome = await _service.StartAsync(Owner, new StartUploadRequest("Third", "c.zip", 200, null), Ct);

        Assert.Equal(UploadOutcomeKind.LimitReached, outcome.Kind);
    }

    [Fact]
    public async Task A_new_version_goes_into_the_owners_existing_package()
    {
        var first = await Started();

        var second = await Started(packageId: first.PackageId, title: null);

        Assert.Equal(first.PackageId, second.PackageId);
        Assert.Single(_store.Packages);
        Assert.Equal(2, _store.Versions.Count);
    }

    [Fact]
    public async Task Someone_elses_package_is_not_found()
    {
        var first = await Started();

        var outcome = await _service.StartAsync(Stranger, new StartUploadRequest(null, "a.zip", 6, first.PackageId), Ct);

        Assert.Equal(UploadOutcomeKind.NotFound, outcome.Kind);
    }

    [Fact]
    public async Task Chunks_in_order_with_the_right_sizes_are_kept()
    {
        var status = await Started(size: 6);

        Assert.Equal(UploadOutcomeKind.Ok, (await _service.AppendChunkAsync(Owner, status.UploadId, 0, Bytes(1, 2, 3, 4), Ct)).Kind);
        var last = await _service.AppendChunkAsync(Owner, status.UploadId, 1, Bytes(5, 6), Ct);

        Assert.Equal(UploadOutcomeKind.Ok, last.Kind);
        Assert.Equal(2, last.Status!.ChunksReceived);
        Assert.Equal([1, 2, 3, 4, 5, 6], _quarantine.Uploads[status.UploadId].ToArray());
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[] { 1, 2, 3, 4, 5 })]
    public async Task A_chunk_of_the_wrong_size_is_refused_and_nothing_of_it_kept(byte[] data)
    {
        var status = await Started(size: 6);

        var outcome = await _service.AppendChunkAsync(Owner, status.UploadId, 0, Bytes(data), Ct);

        Assert.Equal(UploadOutcomeKind.Invalid, outcome.Kind);
        Assert.Equal(0, outcome.ExpectedIndex);
        Assert.Empty(_quarantine.Uploads[status.UploadId].ToArray());
        Assert.Empty(_quarantine.Pending);
    }

    [Fact]
    public async Task A_chunk_out_of_order_is_a_conflict_that_names_the_next_index()
    {
        var status = await Started(size: 10);
        await _service.AppendChunkAsync(Owner, status.UploadId, 0, Bytes(1, 2, 3, 4), Ct);

        var outcome = await _service.AppendChunkAsync(Owner, status.UploadId, 2, Bytes(9, 10), Ct);

        Assert.Equal(UploadOutcomeKind.Conflict, outcome.Kind);
        Assert.Equal(1, outcome.ExpectedIndex);
        Assert.Empty(_quarantine.Pending);
    }

    [Fact]
    public async Task Someone_elses_upload_is_not_found_for_every_operation()
    {
        var status = await Started();

        Assert.Equal(UploadOutcomeKind.NotFound, (await _service.AppendChunkAsync(Stranger, status.UploadId, 0, Bytes(1, 2, 3, 4), Ct)).Kind);
        Assert.Equal(UploadOutcomeKind.NotFound, (await _service.CompleteAsync(Stranger, status.UploadId, Ct)).Kind);
        Assert.Equal(UploadOutcomeKind.NotFound, (await _service.GetAsync(Stranger, status.UploadId, Ct)).Kind);
        Assert.Equal(UploadOutcomeKind.NotFound, (await _service.GetAsync(Owner, Guid.NewGuid(), Ct)).Kind);
    }

    [Fact]
    public async Task Completing_before_every_chunk_arrived_is_a_conflict()
    {
        var status = await Started(size: 6);
        await _service.AppendChunkAsync(Owner, status.UploadId, 0, Bytes(ZipStart), Ct);

        var outcome = await _service.CompleteAsync(Owner, status.UploadId, Ct);

        Assert.Equal(UploadOutcomeKind.Conflict, outcome.Kind);
        Assert.Equal(1, outcome.ExpectedIndex);
    }

    [Fact]
    public async Task A_complete_zip_is_queued_for_checking_now()
    {
        var status = await Started(size: 6);
        await _service.AppendChunkAsync(Owner, status.UploadId, 0, Bytes(ZipStart), Ct);
        await _service.AppendChunkAsync(Owner, status.UploadId, 1, Bytes(0, 0), Ct);

        var outcome = await _service.CompleteAsync(Owner, status.UploadId, Ct);

        Assert.Equal(UploadOutcomeKind.Accepted, outcome.Kind);
        var version = Assert.Single(_store.Versions);
        Assert.Equal(PackageState.Queued, version.State);
        Assert.Equal(_clock.UtcNow, version.NextAttemptAt);
        Assert.Contains(status.UploadId, _quarantine.Finished);
    }

    [Fact]
    public async Task A_completed_upload_that_is_not_a_zip_is_deleted_with_its_new_package()
    {
        var status = await Started(size: 4);
        await _service.AppendChunkAsync(Owner, status.UploadId, 0, Bytes((byte)'<', (byte)'h', (byte)'t', (byte)'m'), Ct);

        var outcome = await _service.CompleteAsync(Owner, status.UploadId, Ct);

        Assert.Equal(UploadOutcomeKind.Invalid, outcome.Kind);
        Assert.Contains("zip", outcome.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_store.Versions);
        Assert.Empty(_store.Packages);
        Assert.False(_quarantine.Uploads.ContainsKey(status.UploadId));
    }

    [Fact]
    public async Task A_non_zip_new_version_keeps_the_package_and_its_other_versions()
    {
        var first = await Started(size: 4);
        var second = await Started(size: 4, packageId: first.PackageId, title: null);
        await _service.AppendChunkAsync(Owner, second.UploadId, 0, Bytes(1, 2, 3, 4), Ct);

        await _service.CompleteAsync(Owner, second.UploadId, Ct);

        Assert.Single(_store.Packages);
        Assert.Single(_store.Versions);
    }

    [Fact]
    public async Task The_status_tells_a_client_where_to_resume()
    {
        var status = await Started(size: 10);
        await _service.AppendChunkAsync(Owner, status.UploadId, 0, Bytes(1, 2, 3, 4), Ct);

        var outcome = await _service.GetAsync(Owner, status.UploadId, Ct);

        Assert.Equal(1, outcome.Status!.ChunksReceived);
        Assert.Equal(3, outcome.Status.ChunkCount);
    }

    [Fact]
    public void The_chunk_size_may_not_exceed_8_mib()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new UploadOptions(8 * 1024 * 1024 + 1));
        Assert.Equal(8 * 1024 * 1024, UploadOptions.Default.ChunkSize);
    }
}
