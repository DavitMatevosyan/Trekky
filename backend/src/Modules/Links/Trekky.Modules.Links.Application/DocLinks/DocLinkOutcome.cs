namespace Trekky.Modules.Links.Application.DocLinks;

/// <summary>How a link request ended; each maps to one HTTP answer.</summary>
internal enum DocLinkOutcome
{
    Linked,
    WorkItemNotFound,

    /// <summary>The item's project has no docs repository linked.</summary>
    DocsNotLinked,

    /// <summary>GitHub cannot be reached and nothing is cached, so the doc cannot be checked.</summary>
    DocsUnavailable,

    /// <summary>No such doc in the project's docs folder.</summary>
    DocNotFound,
    AlreadyLinked,

    /// <summary>The item has <c>Link.MaxDocLinksPerWorkItem</c> doc links already.</summary>
    TooManyLinks,
}
