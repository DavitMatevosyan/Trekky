namespace Trekky.Modules.GitHub.Application.Edits;

/// <summary>A draft request's outcome; the draft when saved or stale, the existing draft's id when one already exists.</summary>
internal sealed record DraftResult(DocEditOutcome Outcome, VersionedDocDraft? Draft = null, Guid? ExistingDraftId = null);
