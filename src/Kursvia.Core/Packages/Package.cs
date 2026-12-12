namespace Kursvia.Core.Packages;

/// <summary>A customer's course: a title and the versions uploaded for it; one version is live (UPL-008).</summary>
public sealed class Package
{
    public const int MaxTitleLength = 120;

    private Package()
    {
        Title = string.Empty;
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public string Title { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The version dispatches and embeds launch; null until the first version is ready.</summary>
    public Guid? LiveVersionId { get; private set; }

    public static Package Create(Guid id, Guid ownerId, string title, DateTimeOffset now) => new()
    {
        Id = id,
        OwnerId = ownerId,
        Title = ValidTitle(title),
        CreatedAt = now,
    };

    public void MakeLive(Guid versionId) => LiveVersionId = versionId;

    /// <summary>1-120 characters of printable text, trimmed (UPL-009).</summary>
    public static string ValidTitle(string? title)
    {
        var trimmed = title?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > MaxTitleLength || trimmed.Any(char.IsControl))
        {
            throw new ArgumentException($"A title is 1 to {MaxTitleLength} characters of ordinary text.", nameof(title));
        }

        return trimmed;
    }
}
