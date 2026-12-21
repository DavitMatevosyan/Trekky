namespace Trekky.Modules.Links.Domain;

/// <summary>
/// A link between two entities, possibly of different products (TREK-78, ADR-0043): each end is an EntityRef
/// (type, id, key, url), so new kinds of links need no schema change. Links are created and deleted, never edited,
/// except that a doc end follows its doc when Trekky moves the doc (TREK-131): then its key and url change.
/// What an end looks like now (title, status, whether it still exists) is read from its owner, never from the row.
/// </summary>
internal sealed class Link
{
    public const int TypeMaxLength = 32;

    public const int KeyMaxLength = 1024;

    public const int UrlMaxLength = 2048;

    /// <summary>Links one work item may have to docs.</summary>
    public const int MaxDocLinksPerWorkItem = 50;

    public Guid Id { get; init; }

    public Guid OrgId { get; init; }

    /// <summary>The source's type, e.g. <see cref="LinkEntityTypes.WorkItem"/>.</summary>
    public string FromType { get; init; } = string.Empty;

    public Guid FromId { get; init; }

    /// <summary>The source's human key when it has one, e.g. <c>TREK-78</c>.</summary>
    public string? FromKey { get; init; }

    public string? FromUrl { get; init; }

    /// <summary>The target's type, e.g. <see cref="LinkEntityTypes.Doc"/>.</summary>
    public string ToType { get; init; } = string.Empty;

    /// <summary>For a doc: its project, whose linked repository holds it.</summary>
    public Guid ToId { get; init; }

    /// <summary>For a doc: its path inside the docs folder, e.g. <c>guide/setup.md</c>.</summary>
    public string? ToKey { get; set; }

    /// <summary>For a doc: the file on GitHub when it was linked.</summary>
    public string? ToUrl { get; set; }

    public Guid CreatedBy { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}
