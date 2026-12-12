using Kursvia.Core.Packages;
using Kursvia.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace Kursvia.Infrastructure.Tests.Storage;

/// <summary>PIP-013: a checked directory becomes a label's content in one rename, readable but not writable by others.</summary>
public sealed class DiskContentStoreTests : IDisposable
{
    private static readonly ContentLabel Label = ContentLabel.Parse("abcdefghijklmnopqrstuvwxyz");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "kursvia-tests", Guid.NewGuid().ToString("N"));
    private readonly DiskContentStore _store;

    public DiskContentStoreTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "content"));
        _store = new DiskContentStore(Options.Create(new ContentStoreOptions { Root = Path.Combine(_root, "content") }));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string CheckedDirectory()
    {
        var dir = Path.Combine(_root, "work", Guid.NewGuid().ToString("N"), "content");
        Directory.CreateDirectory(Path.Combine(dir, "story_content"));
        File.WriteAllText(Path.Combine(dir, "index.html"), "<!doctype html>");
        File.WriteAllText(Path.Combine(dir, "story_content", "user.js"), "var a;");
        return dir;
    }

    [Fact]
    public async Task Publishing_moves_the_directory_under_the_label()
    {
        var source = CheckedDirectory();

        await _store.PublishAsync(source, Label, TestContext.Current.CancellationToken);

        Assert.True(_store.Exists(Label));
        Assert.False(Directory.Exists(source));
        Assert.Equal("var a;", await File.ReadAllTextAsync(Path.Combine(_root, "content", Label.Value, "story_content", "user.js"), TestContext.Current.CancellationToken));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Published_files_are_read_only_to_everyone_but_the_owner()
    {
        await _store.PublishAsync(CheckedDirectory(), Label, TestContext.Current.CancellationToken);

        var labelDir = Path.Combine(_root, "content", Label.Value);
        Assert.Equal(DiskContentStore.DirectoryMode, File.GetUnixFileMode(labelDir));
        Assert.Equal(DiskContentStore.DirectoryMode, File.GetUnixFileMode(Path.Combine(labelDir, "story_content")));
        Assert.Equal(DiskContentStore.FileMode, File.GetUnixFileMode(Path.Combine(labelDir, "index.html")));
    }

    [Fact]
    public async Task A_label_is_never_published_twice()
    {
        await _store.PublishAsync(CheckedDirectory(), Label, TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<IOException>(() => _store.PublishAsync(CheckedDirectory(), Label, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Removing_a_label_takes_it_away()
    {
        await _store.PublishAsync(CheckedDirectory(), Label, TestContext.Current.CancellationToken);

        await _store.RemoveAsync(Label, TestContext.Current.CancellationToken);

        Assert.False(_store.Exists(Label));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_root, "content")));
    }

    [Fact]
    public void An_unknown_label_does_not_exist()
    {
        Assert.False(_store.Exists(ContentLabel.Parse("zzzzzzzzzzzzzzzzzzzzzzzzzz")));
    }
}
