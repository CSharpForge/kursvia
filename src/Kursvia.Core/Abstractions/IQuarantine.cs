namespace Kursvia.Core.Abstractions;

/// <summary>
/// Where uploads wait before and while they are checked (UPL-004): one directory per version, named by the version id,
/// never by anything the customer sent. Nothing here is ever served.
/// </summary>
public interface IQuarantine
{
    Task CreateAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>Writes an incoming chunk aside, reading at most <paramref name="maxBytes"/> + 1 bytes; returns how many arrived.</summary>
    Task<long> ReceiveChunkAsync(Guid versionId, Stream data, long maxBytes, CancellationToken cancellationToken);

    /// <summary>Appends the chunk written aside to the upload.</summary>
    Task AcceptChunkAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>Throws away the chunk written aside.</summary>
    Task DiscardChunkAsync(Guid versionId, CancellationToken cancellationToken);

    /// <summary>Turns the received parts into the archive the pipeline reads; returns its first bytes.</summary>
    Task<byte[]> FinishAsync(Guid versionId, int headerBytes, CancellationToken cancellationToken);

    string ArchivePath(Guid versionId);

    Task DeleteAsync(Guid versionId, CancellationToken cancellationToken);
}

/// <summary>Scratch space for one pipeline run, on the same file system as the content root so publishing is a rename.</summary>
public interface IWorkArea
{
    /// <summary>A fresh, empty directory path for this version (anything left from an earlier run is removed first).</summary>
    string Prepare(Guid versionId);

    void Delete(Guid versionId);
}
