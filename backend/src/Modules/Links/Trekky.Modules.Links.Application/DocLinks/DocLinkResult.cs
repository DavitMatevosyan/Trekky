using Trekky.Modules.Links.Application.Contracts;

namespace Trekky.Modules.Links.Application.DocLinks;

/// <summary>How a link request ended and, when <see cref="DocLinkOutcome.Linked"/>, the new link.</summary>
internal sealed record DocLinkResult(DocLinkOutcome Outcome, DocLink? Link = null);
