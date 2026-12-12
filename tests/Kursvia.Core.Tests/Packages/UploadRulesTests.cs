using Kursvia.Core.Packages;

namespace Kursvia.Core.Tests.Packages;

/// <summary>UPL-009 (titles), UPL-011 (exact chunk sizes, in order), UPL-003 (never more than declared).</summary>
public class UploadRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);
    private const int Chunk = 8 * 1024 * 1024;

    private static PackageVersion Upload(long declared) =>
        PackageVersion.StartUpload(Guid.NewGuid(), Guid.NewGuid(), "course.zip", declared, Chunk, Now);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(Chunk, 1)]
    [InlineData(Chunk + 1L, 2)]
    [InlineData(500L * 1024 * 1024, 63)]
    public void The_chunk_count_follows_from_the_declared_size(long declared, int expected)
    {
        Assert.Equal(expected, Upload(declared).ChunkCount);
    }

    [Fact]
    public void Chunks_are_accepted_in_order_with_exact_sizes_and_the_last_is_the_remainder()
    {
        var v = Upload(Chunk + 100L);

        v.RecordChunk(0, Chunk);
        Assert.False(v.IsUploadComplete);
        v.RecordChunk(1, 100);

        Assert.True(v.IsUploadComplete);
        Assert.Equal(Chunk + 100L, v.BytesReceived);
    }

    [Theory]
    [InlineData(0, Chunk - 1L)]
    [InlineData(0, Chunk + 1L)]
    [InlineData(0, 0L)]
    public void A_chunk_of_the_wrong_size_is_refused(int index, long length)
    {
        var v = Upload(Chunk + 100L);

        var ex = Assert.Throws<ChunkRejectedException>(() => v.RecordChunk(index, length));
        Assert.Equal(0, ex.ExpectedIndex);
        Assert.Equal(0, v.ChunksReceived);
    }

    [Fact]
    public void The_last_chunk_must_be_exactly_the_remainder()
    {
        var v = Upload(Chunk + 100L);
        v.RecordChunk(0, Chunk);

        Assert.Throws<ChunkRejectedException>(() => v.RecordChunk(1, 101));
        Assert.Throws<ChunkRejectedException>(() => v.RecordChunk(1, Chunk));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void A_chunk_out_of_order_is_refused_and_says_which_is_expected(int index)
    {
        var v = Upload(3L * Chunk);

        var ex = Assert.Throws<ChunkRejectedException>(() => v.RecordChunk(index, Chunk));
        Assert.Equal(0, ex.ExpectedIndex);
    }

    [Fact]
    public void A_chunk_already_received_is_refused_with_the_next_index()
    {
        var v = Upload(3L * Chunk);
        v.RecordChunk(0, Chunk);

        var ex = Assert.Throws<ChunkRejectedException>(() => v.RecordChunk(0, Chunk));
        Assert.Equal(1, ex.ExpectedIndex);
    }

    [Fact]
    public void No_chunk_is_accepted_past_the_declared_size()
    {
        var v = Upload(100);
        v.RecordChunk(0, 100);

        Assert.Throws<ChunkRejectedException>(() => v.RecordChunk(1, 1));
        Assert.Equal(100, v.BytesReceived);
    }

    [Fact]
    public void Queueing_needs_every_chunk()
    {
        var v = Upload(Chunk + 1L);
        v.RecordChunk(0, Chunk);

        Assert.Throws<InvalidPackageStateTransitionException>(() => v.MarkQueued(Now));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void A_declared_size_must_be_positive(long declared)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Upload(declared));
    }

    [Theory]
    [InlineData("Forklift basics", "Forklift basics")]
    [InlineData("  Onboarding 2027  ", "Onboarding 2027")]
    [InlineData("Sécurité incendie", "Sécurité incendie")]
    public void Titles_are_trimmed_printable_text(string given, string expected)
    {
        Assert.Equal(expected, Package.Create(Guid.NewGuid(), Guid.NewGuid(), given, Now).Title);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Tab\there")]
    [InlineData("New\nline")]
    public void Empty_or_control_character_titles_are_refused(string given)
    {
        Assert.Throws<ArgumentException>(() => Package.Create(Guid.NewGuid(), Guid.NewGuid(), given, Now));
    }

    [Fact]
    public void Titles_over_120_characters_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Package.Create(Guid.NewGuid(), Guid.NewGuid(), new string('a', 121), Now));
        Assert.Equal(120, Package.Create(Guid.NewGuid(), Guid.NewGuid(), new string('a', 120), Now).Title.Length);
    }

    [Theory]
    [InlineData("course.zip", "course.zip")]
    [InlineData("C:\\Users\\me\\Desktop\\course.zip", "course.zip")]
    [InlineData("../../etc/course.zip", "course.zip")]
    [InlineData("bad\u0000name.zip", "badname.zip")]
    [InlineData("", "upload.zip")]
    public void The_original_file_name_is_kept_only_as_a_plain_display_name(string given, string expected)
    {
        var v = PackageVersion.StartUpload(Guid.NewGuid(), Guid.NewGuid(), given, 10, Chunk, Now);

        Assert.Equal(expected, v.OriginalFileName);
    }
}
