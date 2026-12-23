using Microsoft.EntityFrameworkCore;
using Trekky.Modules.GitHub.Domain;
using Trekky.Persistence.Outbox;

namespace Trekky.Modules.GitHub.Persistence;

/// <summary>
/// The github schema (TREK-74): connected app <c>installations</c>, each project's <c>project_repositories</c> link and
/// the module's <c>outbox</c>. No tokens or keys are stored here (ADR-0028).
/// </summary>
internal sealed class GitHubDbContext(DbContextOptions<GitHubDbContext> options) : DbContext(options)
{
    public const string Schema = "github";

    public const string InstallationsTable = "installations";

    public const string ProjectRepositoriesTable = "project_repositories";

    /// <summary>
    /// GitHub's installation id is unique across organizations: RLS hides the other organization's row, so a violation
    /// means "connected elsewhere" (409).
    /// </summary>
    public const string InstallationIdIndexName = "ux_installations_installation_id";

    /// <summary>One link per project; a violation means another request linked it first.</summary>
    public const string ProjectIndexName = "ux_project_repositories_project";

    public const string DocTreesTable = "doc_trees";

    public const string DocFilesTable = "doc_files";

    /// <summary>One cache per link; a violation means another request created it first.</summary>
    public const string DocTreeLinkIndexName = "ux_doc_trees_link";

    /// <summary>One row per path in a cache; a violation means another refresh wrote the file first.</summary>
    public const string DocFilePathIndexName = "ux_doc_files_tree_path";

    /// <summary>
    /// The Postgres text search configuration of the search queries (ADR-0033). It must match the one the
    /// <c>doc_files.search</c> column was generated with in migration DocsCache; changing it needs a new migration.
    /// <c>simple</c> lower-cases words without stemming, so it treats every language alike and matches code names as
    /// written.
    /// </summary>
    public const string SearchConfiguration = "simple";

    public const string DocDraftsTable = "doc_drafts";

    public const string DocSubmissionsTable = "doc_submissions";

    /// <summary>One draft per user and doc; a violation means the user started the same draft twice at once.</summary>
    public const string DocDraftUserPathIndexName = "ux_doc_drafts_link_user_path";

    public const string WebhookDeliveriesTable = "webhook_deliveries";

    public const string PullRequestsTable = "pull_requests";

    /// <summary>GitHub's delivery id is unique; a violation means GitHub redelivered an event Trekky already has.</summary>
    public const string WebhookDeliveryIdIndexName = "ux_webhook_deliveries_delivery_id";

    /// <summary>One row per pull request; a violation means another delivery recorded it first.</summary>
    public const string PullRequestIndexName = "ux_pull_requests_org_repository_number";

    public DbSet<GitHubInstallation> Installations => Set<GitHubInstallation>();

    public DbSet<ProjectRepository> ProjectRepositories => Set<ProjectRepository>();

    public DbSet<DocTree> DocTrees => Set<DocTree>();

    public DbSet<DocFile> DocFiles => Set<DocFile>();

    public DbSet<DocDraft> DocDrafts => Set<DocDraft>();

    public DbSet<DocSubmission> DocSubmissions => Set<DocSubmission>();

    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();

    public DbSet<LinkedPullRequest> PullRequests => Set<LinkedPullRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.AddOutbox();

        modelBuilder.Entity<GitHubInstallation>(installation =>
        {
            installation.ToTable(InstallationsTable, table =>
                table.HasCheckConstraint("ck_installations_installation_id", "installation_id > 0"));
            installation.HasKey(i => i.Id);
            installation.Property(i => i.Id).ValueGeneratedNever();
            installation.Property(i => i.AccountLogin).HasMaxLength(GitHubInstallation.AccountLoginMaxLength).IsRequired();
            installation.Property(i => i.AccountType).HasMaxLength(GitHubInstallation.AccountTypeMaxLength).IsRequired();

            installation.HasIndex(i => i.InstallationId).HasDatabaseName(InstallationIdIndexName).IsUnique();
            installation.HasIndex(i => i.OrgId).HasDatabaseName("ix_installations_org");
        });

        modelBuilder.Entity<ProjectRepository>(link =>
        {
            link.ToTable(ProjectRepositoriesTable, table =>
            {
                table.HasCheckConstraint("ck_project_repositories_repository_id", "repository_id > 0");
                table.HasCheckConstraint(
                    "ck_project_repositories_docs_path", $"char_length(docs_path) <= {DocsPath.MaxLength}");
                table.HasCheckConstraint(
                    "ck_project_repositories_branch", $"char_length(branch) BETWEEN 1 AND {BranchName.MaxLength}");
                table.HasCheckConstraint(
                    "ck_project_repositories_done_branch", $"char_length(done_branch) BETWEEN 1 AND {BranchName.MaxLength}");
            });
            link.HasKey(l => l.Id);
            link.Property(l => l.Id).ValueGeneratedNever();
            link.Property(l => l.InstallationRowId).HasColumnName("installation_id");
            link.Property(l => l.RepositoryFullName).HasColumnName("repository").HasMaxLength(ProjectRepository.RepositoryMaxLength).IsRequired();
            link.Property(l => l.DocsPath).HasMaxLength(DocsPath.MaxLength).IsRequired();
            link.Property(l => l.Branch).HasMaxLength(BranchName.MaxLength).IsRequired();
            link.Property(l => l.DoneBranch).HasMaxLength(BranchName.MaxLength).IsRequired().HasDefaultValue(ProjectRepository.DefaultBranch);
            link.Property(l => l.Version).IsRowVersion();

            // Disconnecting an installation removes the links that used it (both rows are this module's own).
            link.HasOne<GitHubInstallation>()
                .WithMany()
                .HasForeignKey(l => l.InstallationRowId)
                .OnDelete(DeleteBehavior.Cascade);

            link.HasIndex(l => l.ProjectId).HasDatabaseName(ProjectIndexName).IsUnique();
            link.HasIndex(l => l.OrgId).HasDatabaseName("ix_project_repositories_org");
            link.HasIndex(l => new { l.OrgId, l.RepositoryId }).HasDatabaseName("ix_project_repositories_org_repository");
        });

        modelBuilder.Entity<DocTree>(tree =>
        {
            tree.ToTable(DocTreesTable);
            tree.HasKey(t => t.Id);
            tree.Property(t => t.Id).ValueGeneratedNever();
            tree.Property(t => t.Source).HasMaxLength(64 + BranchName.MaxLength + DocsPath.MaxLength).IsRequired();
            tree.Property(t => t.CommitSha).HasMaxLength(64);
            tree.Property(t => t.CommitMessage).HasMaxLength(DocFile.TitleMaxLength);
            tree.Property(t => t.CommitAuthor).HasMaxLength(200);

            // Unlinking a project or disconnecting its installation drops the cache with the link.
            tree.HasOne<ProjectRepository>()
                .WithMany()
                .HasForeignKey(t => t.LinkId)
                .OnDelete(DeleteBehavior.Cascade);

            tree.HasIndex(t => t.LinkId).HasDatabaseName(DocTreeLinkIndexName).IsUnique();
            tree.HasIndex(t => t.OrgId).HasDatabaseName("ix_doc_trees_org");
        });

        modelBuilder.Entity<DocFile>(file =>
        {
            file.ToTable(DocFilesTable, table =>
                table.HasCheckConstraint("ck_doc_files_size", "size >= 0"));
            file.HasKey(f => f.Id);
            file.Property(f => f.Id).ValueGeneratedNever();
            file.Property(f => f.Path).HasMaxLength(DocFile.PathMaxLength).IsRequired();
            file.Property(f => f.BlobSha).HasMaxLength(64).IsRequired();
            file.Property(f => f.Title).HasMaxLength(DocFile.TitleMaxLength).IsRequired();
            file.Property(f => f.CommitSha).HasMaxLength(64);
            file.Property(f => f.CommitMessage).HasMaxLength(DocFile.TitleMaxLength);
            file.Property(f => f.CommitAuthor).HasMaxLength(200);

            file.HasOne<DocTree>()
                .WithMany()
                .HasForeignKey(f => f.TreeId)
                .OnDelete(DeleteBehavior.Cascade);

            file.HasIndex(f => new { f.TreeId, f.Path }).HasDatabaseName(DocFilePathIndexName).IsUnique();
            file.HasIndex(f => f.OrgId).HasDatabaseName("ix_doc_files_org");

            // The generated tsvector column "search" and its GIN index are added in the migration's SQL and are not
            // mapped: only the search query reads them (DocsSearch).
        });

        modelBuilder.Entity<DocDraft>(draft =>
        {
            draft.ToTable(DocDraftsTable);
            draft.HasKey(d => d.Id);
            draft.Property(d => d.Id).ValueGeneratedNever();
            draft.Property(d => d.Path).HasMaxLength(DocFile.PathMaxLength).IsRequired();
            draft.Property(d => d.DocsPath).HasMaxLength(DocsPath.MaxLength).IsRequired();
            draft.Property(d => d.BaseBlobSha).HasMaxLength(64);
            draft.Property(d => d.Content).IsRequired();
            draft.Property(d => d.Version).IsRowVersion();

            // Unlinking the project or disconnecting its installation drops unsubmitted drafts with the link.
            draft.HasOne<ProjectRepository>()
                .WithMany()
                .HasForeignKey(d => d.LinkId)
                .OnDelete(DeleteBehavior.Cascade);

            draft.HasIndex(d => new { d.LinkId, d.UserId, d.Path }).HasDatabaseName(DocDraftUserPathIndexName).IsUnique();
            draft.HasIndex(d => d.OrgId).HasDatabaseName("ix_doc_drafts_org");
        });

        modelBuilder.Entity<DocSubmission>(submission =>
        {
            submission.ToTable(DocSubmissionsTable, table =>
                table.HasCheckConstraint("ck_doc_submissions_pull_request_number", "pull_request_number > 0"));
            submission.HasKey(s => s.Id);
            submission.Property(s => s.Id).ValueGeneratedNever();
            submission.Property(s => s.Path).HasMaxLength(DocFile.PathMaxLength).IsRequired();
            submission.Property(s => s.PreviousPath).HasMaxLength(DocFile.PathMaxLength);
            submission.Property(s => s.Branch).HasMaxLength(BranchName.MaxLength).IsRequired();
            submission.Property(s => s.PullRequestUrl).HasMaxLength(500).IsRequired();
            submission.Property(s => s.Summary).HasMaxLength(DocSubmission.SummaryMaxLength).IsRequired();
            submission.Property(s => s.Status).HasConversion<string>().HasMaxLength(32);

            submission.HasOne<ProjectRepository>()
                .WithMany()
                .HasForeignKey(s => s.LinkId)
                .OnDelete(DeleteBehavior.Cascade);

            submission.HasIndex(s => new { s.LinkId, s.Path }).HasDatabaseName("ix_doc_submissions_link_path");

            // A doc's page also lists the moves away from it (TREK-131); only moves have a previous path.
            submission.HasIndex(s => new { s.LinkId, s.PreviousPath })
                .HasDatabaseName("ix_doc_submissions_link_previous_path")
                .HasFilter("previous_path IS NOT NULL");
            submission.HasIndex(s => s.OrgId).HasDatabaseName("ix_doc_submissions_org");
        });

        modelBuilder.Entity<WebhookDelivery>(delivery =>
        {
            delivery.ToTable(WebhookDeliveriesTable, table =>
            {
                table.HasCheckConstraint("ck_webhook_deliveries_attempts", "attempts >= 0");
                table.HasCheckConstraint(
                    "ck_webhook_deliveries_status", "status IN ('pending', 'processed', 'ignored', 'failed')");
            });
            delivery.HasKey(d => d.Id);
            delivery.Property(d => d.Id).ValueGeneratedNever();
            delivery.Property(d => d.Event).HasMaxLength(WebhookDelivery.EventMaxLength).IsRequired();
            delivery.Property(d => d.Action).HasMaxLength(WebhookDelivery.ActionMaxLength).IsRequired();
            delivery.Property(d => d.Repository).HasMaxLength(ProjectRepository.RepositoryMaxLength).IsRequired();
            delivery.Property(d => d.Branch).HasMaxLength(BranchName.MaxLength).IsRequired();
            delivery.Property(d => d.WorkItemKey).HasMaxLength(32);
            delivery.Property(d => d.Status).HasMaxLength(16).IsRequired();
            delivery.Property(d => d.Detail).HasMaxLength(WebhookDelivery.DetailMaxLength);

            delivery.HasIndex(d => d.DeliveryId).HasDatabaseName(WebhookDeliveryIdIndexName).IsUnique();

            // The admin log reads newest first; ids are UUIDv7, so they sort by time.
            delivery.HasIndex(d => new { d.OrgId, d.Id }).HasDatabaseName("ix_webhook_deliveries_org_id");
        });

        modelBuilder.Entity<LinkedPullRequest>(pullRequest =>
        {
            pullRequest.ToTable(PullRequestsTable, table =>
            {
                table.HasCheckConstraint("ck_pull_requests_number", "number > 0");
                table.HasCheckConstraint("ck_pull_requests_state", "state IN ('open', 'draft', 'merged', 'closed')");
            });
            pullRequest.HasKey(p => p.Id);
            pullRequest.Property(p => p.Id).ValueGeneratedNever();
            pullRequest.Property(p => p.Repository).HasMaxLength(ProjectRepository.RepositoryMaxLength).IsRequired();
            pullRequest.Property(p => p.Title).HasMaxLength(LinkedPullRequest.TitleMaxLength).IsRequired();
            pullRequest.Property(p => p.Url).HasMaxLength(LinkedPullRequest.UrlMaxLength).IsRequired();
            pullRequest.Property(p => p.State).HasMaxLength(16).IsRequired();
            pullRequest.Property(p => p.HeadBranch).HasMaxLength(BranchName.MaxLength).IsRequired();
            pullRequest.Property(p => p.BaseBranch).HasMaxLength(BranchName.MaxLength).IsRequired();
            pullRequest.Property(p => p.GitHubUpdatedAt).HasColumnName("github_updated_at");

            // Unlinking the project or disconnecting its installation drops the copies with the link.
            pullRequest.HasOne<ProjectRepository>()
                .WithMany()
                .HasForeignKey(p => p.LinkId)
                .OnDelete(DeleteBehavior.Cascade);
            pullRequest.HasIndex(p => p.LinkId).HasDatabaseName("ix_pull_requests_link");

            pullRequest.HasIndex(p => new { p.OrgId, p.RepositoryId, p.Number }).HasDatabaseName(PullRequestIndexName).IsUnique();
            pullRequest.HasIndex(p => new { p.OrgId, p.WorkItemId }).HasDatabaseName("ix_pull_requests_org_work_item");
        });
    }
}
