using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Application.Edits;
using Trekky.Modules.GitHub.Application.GitHub;
using Trekky.Modules.GitHub.Application.Repositories;
using Trekky.Modules.GitHub.Domain;
using Trekky.Modules.GitHub.Persistence;
using Trekky.Modules.Identity.Application.Contracts;
using Trekky.Modules.Projects.Application.Contracts;
using Trekky.Persistence.Outbox;
using Trekky.SharedKernel;

namespace Trekky.Modules.GitHub.Infrastructure;

/// <summary>
/// Drafts and their submission as pull requests (TREK-76, ADR-0035). A submit asks GitHub for the doc's current blob
/// first: if it is not the draft's base, the user gets the current text to merge with instead of a pull request.
/// Otherwise it creates a branch, commits the one file as the app, opens the pull request, and only then records the
/// submission and drops the draft, in one transaction.
/// </summary>
internal sealed class DocEditService(
    GitHubDbContext db,
    ITenantContext tenant,
    TimeProvider time,
    IGitHubApp app,
    IGitHubClient github,
    IProjectDirectory projects,
    IUserDirectory users,
    TrekkyLinks links,
    ILogger<DocEditService> logger) : IDocEditService
{
    /// <summary>Pull requests listed per doc.</summary>
    public const int MaxPullRequestsPerDoc = 10;

    /// <summary>Attempts at a free branch name; each uses a new random short id.</summary>
    private const int BranchAttempts = 3;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public async Task<DocDraftList> ListDraftsAsync(Guid projectId, Guid userId, CancellationToken cancellationToken)
    {
        var drafts = await db.DocDrafts.AsNoTracking()
            .Where(d => d.ProjectId == projectId && d.UserId == userId)
            .OrderByDescending(d => d.UpdatedAt)
            .Select(d => new DocDraftSummary(d.Id, d.Path, d.BaseBlobSha == null, d.UpdatedAt))
            .ToListAsync(cancellationToken);
        return new DocDraftList(drafts);
    }

    public async Task<VersionedDocDraft?> GetDraftAsync(Guid projectId, Guid draftId, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await db.DocDrafts.AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == draftId && d.ProjectId == projectId && d.UserId == userId, cancellationToken);
        return draft is null ? null : ToVersioned(draft);
    }

    public async Task<DraftResult> CreateDraftAsync(
        Guid projectId, CreateDocDraftRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (link, outcome) = await FindLinkAsync(projectId, cancellationToken);
        if (link is null)
        {
            return new(outcome);
        }

        var path = DocPath.Normalize(request.Path)!;
        var existing = await db.DocDrafts.AsNoTracking()
            .FirstOrDefaultAsync(d => d.LinkId == link.Link.Id && d.UserId == userId && d.Path == path, cancellationToken);
        if (existing is not null)
        {
            return new(DocEditOutcome.DraftExists, ExistingDraftId: existing.Id);
        }

        var now = time.GetUtcNow();
        var draft = new DocDraft
        {
            Id = Guid.CreateVersion7(now),
            OrgId = tenant.OrgId ?? throw new InvalidOperationException("Saving a draft needs a tenant."),
            LinkId = link.Link.Id,
            ProjectId = projectId,
            UserId = userId,
            RepositoryId = link.Link.RepositoryId,
            DocsPath = link.Link.DocsPath,
            Path = path,
            BaseBlobSha = request.BaseBlobSha,
            Content = request.Content!,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.DocDrafts.Add(draft);
        db.AddActivityEvent(DocEditEvents.Saved(draft, await ProjectKeyAsync(projectId, cancellationToken), now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: GitHubDbContext.DocDraftUserPathIndexName,
        })
        {
            // The same user started this draft twice at once (two tabs): point to the one that was saved.
            db.ChangeTracker.Clear();
            var winner = await db.DocDrafts.AsNoTracking()
                .FirstAsync(d => d.LinkId == link.Link.Id && d.UserId == userId && d.Path == path, cancellationToken);
            return new(DocEditOutcome.DraftExists, ExistingDraftId: winner.Id);
        }

        return new(DocEditOutcome.Created, await GetDraftAsync(projectId, draft.Id, userId, cancellationToken));
    }

    public async Task<DraftResult> SaveDraftAsync(
        Guid projectId, Guid draftId, SaveDocDraftRequest request, string? ifMatch, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var draft = await db.DocDrafts
            .FirstOrDefaultAsync(d => d.Id == draftId && d.ProjectId == projectId && d.UserId == userId, cancellationToken);
        if (draft is null)
        {
            return new(DocEditOutcome.NotFound);
        }

        if (string.IsNullOrEmpty(ifMatch))
        {
            return new(DocEditOutcome.IfMatchRequired);
        }

        if (!VersionedProjectRepositoryLink.IfMatchAccepts(ifMatch, draft.Version))
        {
            return new(DocEditOutcome.Stale, ToVersioned(draft));
        }

        if (draft.Content == request.Content && draft.BaseBlobSha == request.BaseBlobSha)
        {
            // Saved again unchanged: no write, no event.
            return new(DocEditOutcome.Ok, ToVersioned(draft));
        }

        var now = time.GetUtcNow();
        draft.Content = request.Content!;
        draft.BaseBlobSha = request.BaseBlobSha;
        draft.UpdatedAt = now;
        db.AddActivityEvent(DocEditEvents.Saved(draft, await ProjectKeyAsync(projectId, cancellationToken), now));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Saved from another tab since this one read it, or discarded.
            db.ChangeTracker.Clear();
            var current = await GetDraftAsync(projectId, draftId, userId, cancellationToken);
            return current is null ? new(DocEditOutcome.NotFound) : new(DocEditOutcome.Stale, current);
        }

        return new(DocEditOutcome.Ok, await GetDraftAsync(projectId, draftId, userId, cancellationToken));
    }

    public async Task<DocEditOutcome> DiscardDraftAsync(Guid projectId, Guid draftId, Guid userId, CancellationToken cancellationToken)
    {
        var draft = await db.DocDrafts
            .FirstOrDefaultAsync(d => d.Id == draftId && d.ProjectId == projectId && d.UserId == userId, cancellationToken);
        if (draft is null)
        {
            return DocEditOutcome.NotFound;
        }

        db.DocDrafts.Remove(draft);
        db.AddActivityEvent(DocEditEvents.Discarded(draft, await ProjectKeyAsync(projectId, cancellationToken), time.GetUtcNow()));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Discarded or submitted from another tab meanwhile: it is gone either way.
            db.ChangeTracker.Clear();
            return DocEditOutcome.NotFound;
        }

        return DocEditOutcome.Ok;
    }

    public async Task<SubmitResult> SubmitAsync(
        Guid projectId, Guid draftId, SubmitDocDraftRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (linked, outcome) = await FindLinkAsync(projectId, cancellationToken);
        if (linked is null)
        {
            return new(outcome);
        }

        var link = linked.Link;
        var found = await FindSubmittableAsync(link, draftId, userId, cancellationToken);
        if (found is null)
        {
            return new(DocEditOutcome.NotFound);
        }

        // Claim the draft before GitHub is asked anything: a second submit of it (a double click, another window) is
        // refused instead of opening a second pull request. A claim older than SubmitClaimLasts was cut off midway.
        var claimedAt = time.GetUtcNow();
        var claimExpired = claimedAt - DocDraft.SubmitClaimLasts;
        var claimed = await db.DocDrafts
            .Where(d => d.Id == found.Id && (d.SubmittingAt == null || d.SubmittingAt < claimExpired))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.SubmittingAt, claimedAt), cancellationToken);
        if (claimed == 0)
        {
            return new(DocEditOutcome.Submitting);
        }

        // The text as of the claim; a save after it stays a draft (RecordAsync).
        var draft = await FindSubmittableAsync(link, draftId, userId, cancellationToken);
        if (draft is null)
        {
            return new(DocEditOutcome.NotFound);
        }

        var recorded = false;
        try
        {
            var result = await OpenPullRequestAsync(linked, draft, DocEdits.NormalizeSummary(request.Summary!), cancellationToken);
            recorded = result.Outcome == DocEditOutcome.Created;
            return result;
        }
        finally
        {
            if (!recorded)
            {
                // Nothing was opened (or recorded): the draft can be submitted again. Not cancellable, or it stays claimed.
                await db.DocDrafts
                    .Where(d => d.Id == draft.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.SubmittingAt, (DateTimeOffset?)null), CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// The GitHub half of a submit: the conflict check, then branch, commit and pull request; then <see cref="RecordAsync"/>.
    /// </summary>
    private async Task<SubmitResult> OpenPullRequestAsync(
        LinkedRepository linked, DocDraft draft, string summary, CancellationToken cancellationToken)
    {
        var link = linked.Link;
        var installationId = linked.Installation.InstallationId;
        var repository = link.RepositoryFullName;
        var repositoryPath = DocPath.InRepository(link.DocsPath, draft.Path);
        try
        {
            var head = await github.GetBranchHeadAsync(installationId, repository, link.Branch, cancellationToken);
            if (head is null)
            {
                return new(DocEditOutcome.BranchMissing);
            }

            // The conflict check, like an If-Match: the doc on the branch must still be the version the draft started from.
            var currentSha = await github.GetFileShaAsync(installationId, repository, head.Sha, repositoryPath, cancellationToken);
            if (currentSha != draft.BaseBlobSha)
            {
                return await ConflictAsync(linked, currentSha, cancellationToken);
            }

            var current = currentSha is null ? null : await TextOfBlobAsync(linked, currentSha, cancellationToken);
            var text = MatchLineEndings(draft.Content, current);
            if (current is not null && Lf(current) == Lf(text))
            {
                return new(DocEditOutcome.NoChanges);
            }

            var user = (await users.FindMembersAsync([draft.UserId], cancellationToken)).GetValueOrDefault(draft.UserId);
            var userName = user?.DisplayName ?? "A Trekky user";
            var branch = await CreateBranchAsync(linked, draft.Path, head.Sha, cancellationToken);
            await github.PutFileAsync(
                installationId,
                repository,
                branch,
                repositoryPath,
                Utf8.GetBytes(text),
                DocEdits.CommitMessage(summary, userName, user?.Email),
                currentSha,
                cancellationToken);

            var projectKey = await ProjectKeyAsync(draft.ProjectId, cancellationToken);
            var trekkyUrl = projectKey is null ? null : links.Doc(projectKey, draft.Path);
            var body = trekkyUrl is null ? summary : DocEdits.PullRequestBody(summary, userName, draft.Path, trekkyUrl);
            var pull = await github.CreatePullRequestAsync(
                installationId, repository, branch, link.Branch, DocEdits.PullRequestTitle(summary), body, cancellationToken);

            // The pull request exists now: record it whatever happens to the request (CancellationToken.None).
            var now = time.GetUtcNow();
            var submission = new DocSubmission
            {
                Id = Guid.CreateVersion7(now),
                OrgId = draft.OrgId,
                LinkId = link.Id,
                ProjectId = draft.ProjectId,
                RepositoryId = link.RepositoryId,
                UserId = draft.UserId,
                Path = draft.Path,
                Branch = branch,
                PullRequestNumber = pull.Number,
                PullRequestUrl = pull.HtmlUrl,
                Summary = summary,
                SubmittedAt = now,
                Status = PullRequestStatus.Open,
                StatusCheckedAt = now,
            };
            var draftKept = await RecordAsync(draft, submission, projectKey);
            return new(DocEditOutcome.Created, ToPullRequest(submission), DraftKept: draftKept);
        }
        catch (GitHubWriteConflictException)
        {
            // GitHub refused the commit. If the doc changed meanwhile, show the version that won; if not, it was
            // something else, and GitHub's error says so (502) rather than a conflict the user can't resolve.
            try
            {
                var head = await github.GetBranchHeadAsync(installationId, repository, link.Branch, cancellationToken);
                var currentSha = head is null ? null : await github.GetFileShaAsync(installationId, repository, head.Sha, repositoryPath, cancellationToken);
                if (currentSha == draft.BaseBlobSha)
                {
                    throw new GitHubUnavailableException($"GitHub refused to commit {repositoryPath}.");
                }

                return await ConflictAsync(linked, currentSha, cancellationToken);
            }
            catch (GitHubInstallationGoneException)
            {
                return new(DocEditOutcome.InstallationGone);
            }
        }
        catch (GitHubInstallationGoneException)
        {
            return new(DocEditOutcome.InstallationGone);
        }
    }

    /// <summary>
    /// Records the submission and its event, and drops the draft when it is still the text that was submitted. A draft
    /// saved during the submit is kept (its claim released), so those later changes aren't lost. Returns whether it was kept.
    /// </summary>
    private async Task<bool> RecordAsync(DocDraft draft, DocSubmission submission, string? projectKey)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(CancellationToken.None);
        db.DocSubmissions.Add(submission);
        db.AddActivityEvent(DocEditEvents.Submitted(draft, submission, projectKey, submission.SubmittedAt));
        await db.SaveChangesAsync(CancellationToken.None);

        var deleted = await db.DocDrafts
            .Where(d => d.Id == draft.Id && d.UpdatedAt == draft.UpdatedAt)
            .ExecuteDeleteAsync(CancellationToken.None);
        var kept = 0;
        if (deleted == 0)
        {
            // Saved meanwhile: keep it, released. (Discarded meanwhile: nothing left to keep.)
            kept = await db.DocDrafts
                .Where(d => d.Id == draft.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.SubmittingAt, (DateTimeOffset?)null), CancellationToken.None);
        }

        await transaction.CommitAsync(CancellationToken.None);
        return kept > 0;
    }

    public async Task<SubmitResult> MoveAsync(Guid projectId, MoveDocRequest request, Guid userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (linked, outcome) = await FindLinkAsync(projectId, cancellationToken);
        if (linked is null)
        {
            return new(outcome);
        }

        var link = linked.Link;
        var from = request.Path!;
        var to = request.NewPath!;
        try
        {
            // One move of a doc at a time (a double click, another window, a client retrying, or a move elsewhere): the
            // lock lasts until the pull request is recorded, so a second request is refused at once, or comes after and
            // finds it. The transaction spans the GitHub calls, a few seconds as a rule.
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var key = $"doc-move:{link.Id}:{from}";
            var locked = await db.Database
                .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({key}, 0)) AS \"Value\"")
                .SingleAsync(cancellationToken);
            if (!locked)
            {
                return new(DocEditOutcome.Submitting);
            }

            // A move that made this doc's path and is not recorded as merged yet is read now, so its DocMoved is always
            // written before this move's: links then follow a chain of moves (A → B → C) in order.
            await RecordMovesIntoAsync(linked, from, cancellationToken);

            // The same move already waiting in a pull request: point to it instead.
            var open = await OpenMoveAsync(linked, from, to, cancellationToken);
            var result = open is not null
                ? new SubmitResult(DocEditOutcome.MoveOpen, ToPullRequest(open))
                : await OpenMovePullRequestAsync(linked, from, to, request.BaseBlobSha!, DocEdits.NormalizeSummary(request.Summary!), userId, cancellationToken);
            await transaction.CommitAsync(CancellationToken.None);
            return result;
        }
        catch (GitHubWriteConflictException)
        {
            // GitHub refused the tree: something at the new path's folders is a file (guide.md/x.md with guide.md a file).
            return new(DocEditOutcome.TargetExists);
        }
        catch (GitHubInstallationGoneException)
        {
            return new(DocEditOutcome.InstallationGone);
        }
    }

    /// <summary>The state of every move to <paramref name="path"/> not yet seen merged or closed, read again from GitHub, oldest first.</summary>
    private async Task RecordMovesIntoAsync(LinkedRepository linked, string path, CancellationToken cancellationToken)
    {
        var moves = await db.DocSubmissions
            .Where(s => s.LinkId == linked.Link.Id && s.RepositoryId == linked.Link.RepositoryId
                && s.Path == path && s.PreviousPath != null
                && s.Status != PullRequestStatus.Merged && s.Status != PullRequestStatus.Closed)
            .OrderBy(s => s.SubmittedAt)
            .ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        foreach (var move in moves)
        {
            await RefreshAndSaveAsync(linked, move, now, cancellationToken);
        }
    }

    /// <summary>
    /// An earlier move from <paramref name="from"/> to <paramref name="to"/> whose pull request is still open, its state
    /// read again from GitHub first so one merged or closed since does not count.
    /// </summary>
    private async Task<DocSubmission?> OpenMoveAsync(LinkedRepository linked, string from, string to, CancellationToken cancellationToken)
    {
        var open = await db.DocSubmissions
            .Where(s => s.LinkId == linked.Link.Id && s.RepositoryId == linked.Link.RepositoryId
                && s.PreviousPath == from && s.Path == to
                && s.Status != PullRequestStatus.Merged && s.Status != PullRequestStatus.Closed)
            .OrderByDescending(s => s.SubmittedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (open is null)
        {
            return null;
        }

        await RefreshAndSaveAsync(linked, open, time.GetUtcNow(), cancellationToken);
        return open.Status is PullRequestStatus.Merged or PullRequestStatus.Closed ? null : open;
    }

    /// <summary>
    /// The GitHub half of a move: the conflict check, then one commit that places the doc's blob at the new path and
    /// removes the old one, its branch and pull request; then the submission and its event.
    /// </summary>
    private async Task<SubmitResult> OpenMovePullRequestAsync(
        LinkedRepository linked, string from, string to, string baseBlobSha, string summary, Guid userId, CancellationToken cancellationToken)
    {
        var orgId = tenant.OrgId ?? throw new InvalidOperationException("Moving a doc needs a tenant.");
        var link = linked.Link;
        var installationId = linked.Installation.InstallationId;
        var repository = link.RepositoryFullName;
        var fromInRepository = DocPath.InRepository(link.DocsPath, from);
        var toInRepository = DocPath.InRepository(link.DocsPath, to);

        var head = await github.GetBranchHeadAsync(installationId, repository, link.Branch, cancellationToken);
        if (head is null)
        {
            return new(DocEditOutcome.BranchMissing);
        }

        // The conflict check, like an If-Match: the doc on the branch must still be the version that was opened.
        var currentSha = await github.GetFileShaAsync(installationId, repository, head.Sha, fromInRepository, cancellationToken);
        if (currentSha != baseBlobSha)
        {
            return new(DocEditOutcome.Conflict, CurrentBlobSha: currentSha);
        }

        if (await github.GetPathKindAsync(installationId, repository, head.Sha, toInRepository, cancellationToken) != GitHubPathKind.Missing)
        {
            return new(DocEditOutcome.TargetExists);
        }

        // One commit on the branch head with only this change: the same blob at the new path, the old path removed.
        var user = (await users.FindMembersAsync([userId], cancellationToken)).GetValueOrDefault(userId);
        var userName = user?.DisplayName ?? "A Trekky user";
        var tree = await github.CreateTreeAsync(
            installationId,
            repository,
            head.TreeSha,
            [new GitHubTreeChange(toInRepository, baseBlobSha), new GitHubTreeChange(fromInRepository, null)],
            cancellationToken);
        var commit = await github.CreateCommitAsync(
            installationId, repository, DocEdits.CommitMessage(summary, userName, user?.Email), tree, head.Sha, cancellationToken);
        var branch = await CreateBranchAsync(linked, to, commit, cancellationToken);

        var projectKey = await ProjectKeyAsync(link.ProjectId, cancellationToken);
        var trekkyUrl = projectKey is null ? null : links.Doc(projectKey, to);
        var pull = await github.CreatePullRequestAsync(
            installationId,
            repository,
            branch,
            link.Branch,
            DocEdits.PullRequestTitle(summary),
            DocEdits.MovePullRequestBody(summary, userName, from, to, trekkyUrl),
            cancellationToken);

        // The pull request exists now: record it whatever happens to the request (CancellationToken.None).
        var now = time.GetUtcNow();
        var submission = new DocSubmission
        {
            Id = Guid.CreateVersion7(now),
            OrgId = orgId,
            LinkId = link.Id,
            ProjectId = link.ProjectId,
            RepositoryId = link.RepositoryId,
            UserId = userId,
            Path = to,
            PreviousPath = from,
            Branch = branch,
            PullRequestNumber = pull.Number,
            PullRequestUrl = pull.HtmlUrl,
            Summary = summary,
            SubmittedAt = now,
            Status = PullRequestStatus.Open,
            StatusCheckedAt = now,
        };
        db.DocSubmissions.Add(submission);
        db.AddActivityEvent(DocEditEvents.MoveSubmitted(submission, projectKey));
        await db.SaveChangesAsync(CancellationToken.None);
        return new(DocEditOutcome.Created, ToPullRequest(submission));
    }

    /// <summary>The user's draft in the project's current repository and docs folder, untracked.</summary>
    private Task<DocDraft?> FindSubmittableAsync(ProjectRepository link, Guid draftId, Guid userId, CancellationToken cancellationToken)
        => db.DocDrafts.AsNoTracking().FirstOrDefaultAsync(
            d => d.Id == draftId && d.LinkId == link.Id && d.UserId == userId
                && d.RepositoryId == link.RepositoryId && d.DocsPath == link.DocsPath,
            cancellationToken);

    public async Task<(DocEditOutcome Outcome, DocPullRequestList? List)> ListPullRequestsAsync(
        Guid projectId, string path, CancellationToken cancellationToken)
    {
        var (linked, outcome) = await FindLinkAsync(projectId, cancellationToken);
        if (linked is null)
        {
            return (outcome, null);
        }

        var docPath = DocPath.Normalize(path);
        var submissions = docPath is null
            ? []
            : await db.DocSubmissions
                .Where(s => s.LinkId == linked.Link.Id && s.RepositoryId == linked.Link.RepositoryId
                    && (s.Path == docPath || s.PreviousPath == docPath))
                .OrderByDescending(s => s.SubmittedAt)
                .Take(MaxPullRequestsPerDoc)
                .ToListAsync(cancellationToken);

        var now = time.GetUtcNow();
        // Oldest first, so moves seen merged together write their DocMoved events in the order they happened.
        var stale = submissions
            .Where(s => s.Status is not (PullRequestStatus.Merged or PullRequestStatus.Closed)
                && now - s.StatusCheckedAt >= DocSubmission.StatusFreshFor)
            .OrderBy(s => s.SubmittedAt)
            .ToList();
        if (stale.Count > 0)
        {
            try
            {
                // Each saved as it is read, so a merge seen before GitHub fails on a later one is kept.
                foreach (var submission in stale)
                {
                    await RefreshAndSaveAsync(linked, submission, now, cancellationToken);
                }
            }
            catch (Exception exception) when (exception is GitHubUnavailableException or GitHubInstallationGoneException)
            {
                logger.LogWarning(exception, "Reading pull request states of project {ProjectId} from GitHub failed; showing the last known.", projectId);
                foreach (var entry in db.ChangeTracker.Entries<DocSubmission>())
                {
                    await entry.ReloadAsync(cancellationToken);
                }
            }
        }

        return (DocEditOutcome.Ok, new DocPullRequestList(submissions.Select(ToPullRequest).ToList()));
    }

    /// <summary>The text with the line endings of <paramref name="current"/>: browsers edit with <c>\n</c>, and a file written with <c>\r\n</c> keeps them.</summary>
    internal static string MatchLineEndings(string text, string? current)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lf = Lf(text);
        return current is not null && current.Contains("\r\n", StringComparison.Ordinal)
            ? lf.Replace("\n", "\r\n", StringComparison.Ordinal)
            : lf;
    }

    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>
    /// Reads a submission's state again from GitHub and saves it. A copy of GitHub's state, like the docs cache, so no
    /// activity events (ADR-0035; TREK-79 brings webhooks), except <see cref="DocMovedEvent"/> when a move is seen merged
    /// for the first time (TREK-131): it commits with the state, so the doc's links move exactly when Trekky records the
    /// merge, and only once even when two requests see the merge at the same moment.
    /// </summary>
    private async Task RefreshAndSaveAsync(
        LinkedRepository linked, DocSubmission submission, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var before = submission.Status;
        await RefreshStatusAsync(linked, submission, now, cancellationToken);
        if (submission.PreviousPath is null || before == PullRequestStatus.Merged || submission.Status != PullRequestStatus.Merged)
        {
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        // Inside a move's transaction (MoveAsync) it commits with that; otherwise in its own.
        await using var transaction = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        // The row lock makes a second request wait here, then find it merged already.
        var first = await db.DocSubmissions
            .Where(s => s.Id == submission.Id && s.Status != PullRequestStatus.Merged)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.Status, PullRequestStatus.Merged), cancellationToken);
        if (first == 1)
        {
            var url = GitHubUrls.File(
                linked.Link.RepositoryFullName, linked.Link.Branch, DocPath.InRepository(linked.Link.DocsPath, submission.Path));
            db.AddActivityEvent(DocEditEvents.Moved(submission, await ProjectKeyAsync(submission.ProjectId, cancellationToken), url, now));
        }

        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    private async Task RefreshStatusAsync(LinkedRepository linked, DocSubmission submission, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var installationId = linked.Installation.InstallationId;
        var repository = linked.Link.RepositoryFullName;
        var pull = await github.GetPullRequestAsync(installationId, repository, submission.PullRequestNumber, cancellationToken);
        if (pull is null)
        {
            // Deleted with its repository, or out of the app's reach: keep the last known state.
            submission.StatusCheckedAt = now;
            return;
        }

        var reviews = pull.Open
            ? await github.ListReviewsAsync(installationId, repository, submission.PullRequestNumber, cancellationToken)
            : [];
        var checks = pull.Open && pull.HeadSha.Length > 0
            ? await github.ListCheckRunsAsync(installationId, repository, pull.HeadSha, cancellationToken)
            : null;
        submission.Status = PullRequestStatuses.Of(pull.Open, pull.Merged, reviews, checks);
        if (pull.Open)
        {
            // Checks are read only while the pull request is open; a merged or closed one keeps the last answer.
            submission.ChecksReadable = checks is not null;
        }

        submission.StatusCheckedAt = now;
    }

    private async Task<SubmitResult> ConflictAsync(LinkedRepository linked, string? currentSha, CancellationToken cancellationToken)
        => new(
            DocEditOutcome.Conflict,
            CurrentBlobSha: currentSha,
            CurrentContent: currentSha is null ? null : await TextOfBlobAsync(linked, currentSha, cancellationToken));

    /// <summary>A blob's text, from the docs cache when it holds that version, otherwise from GitHub.</summary>
    private async Task<string> TextOfBlobAsync(LinkedRepository linked, string sha, CancellationToken cancellationToken)
    {
        var cached = await db.DocFiles.AsNoTracking()
            .Where(f => f.BlobSha == sha && f.Content != null)
            .Select(f => f.Content)
            .FirstOrDefaultAsync(cancellationToken);
        return cached ?? DocsService.Decode(
            await github.GetBlobAsync(linked.Installation.InstallationId, linked.Link.RepositoryFullName, sha, cancellationToken));
    }

    /// <summary>Creates <c>docs/&lt;slug&gt;-&lt;short id&gt;</c> at the branch head, with a new short id if the name is taken.</summary>
    private async Task<string> CreateBranchAsync(LinkedRepository linked, string path, string headSha, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= BranchAttempts; attempt++)
        {
            var branch = DocEdits.BranchFor(path, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3)));
            if (await github.CreateBranchAsync(
                    linked.Installation.InstallationId, linked.Link.RepositoryFullName, branch, headSha, cancellationToken))
            {
                return branch;
            }
        }

        throw new GitHubUnavailableException($"GitHub kept refusing new branch names for {path}.");
    }

    private async Task<(LinkedRepository? Linked, DocEditOutcome Outcome)> FindLinkAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var row = await db.ProjectRepositories.AsNoTracking()
            .Where(l => l.ProjectId == projectId)
            .Join(db.Installations.AsNoTracking(), l => l.InstallationRowId, i => i.Id, (link, installation) => new LinkedRepository(link, installation))
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return (null, DocEditOutcome.NotLinked);
        }

        return app.IsConfigured ? (row, DocEditOutcome.Ok) : (null, DocEditOutcome.NotConfigured);
    }

    private async Task<string?> ProjectKeyAsync(Guid projectId, CancellationToken cancellationToken)
        => (await projects.FindAsync(projectId, cancellationToken))?.Key;

    private static VersionedDocDraft ToVersioned(DocDraft draft)
        => new(new DocDraftView(draft.Id, draft.Path, draft.BaseBlobSha, draft.Content, draft.CreatedAt, draft.UpdatedAt), draft.Version);

    private static DocPullRequest ToPullRequest(DocSubmission submission)
        => new(
            submission.Id,
            submission.Path,
            submission.PreviousPath,
            submission.PullRequestNumber,
            submission.PullRequestUrl,
            submission.Branch,
            submission.Summary,
            submission.SubmittedAt,
            JsonNamingPolicy.CamelCase.ConvertName(submission.Status.ToString()),
            submission.ChecksReadable,
            submission.StatusCheckedAt);

    private sealed record LinkedRepository(ProjectRepository Link, GitHubInstallation Installation);
}
