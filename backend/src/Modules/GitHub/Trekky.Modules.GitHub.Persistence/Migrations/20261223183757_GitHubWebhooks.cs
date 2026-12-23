using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Trekky.Persistence.Rls;

#nullable disable

namespace Trekky.Modules.GitHub.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubWebhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "done_branch",
                schema: "github",
                table: "project_repositories",
                type: "character varying(255)",
                maxLength: 255,
                nullable: false,
                defaultValue: "dev");

            migrationBuilder.CreateTable(
                name: "pull_requests",
                schema: "github",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    org_id = table.Column<Guid>(type: "uuid", nullable: false),
                    link_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<long>(type: "bigint", nullable: false),
                    repository = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: false),
                    number = table.Column<int>(type: "integer", nullable: false),
                    title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    state = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    head_branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    base_branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    github_updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pull_requests", x => x.id);
                    table.CheckConstraint("ck_pull_requests_number", "number > 0");
                    table.CheckConstraint("ck_pull_requests_state", "state IN ('open', 'draft', 'merged', 'closed')");
                    table.ForeignKey(
                        name: "fk_pull_requests_project_repositories_link_id",
                        column: x => x.link_id,
                        principalSchema: "github",
                        principalTable: "project_repositories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "webhook_deliveries",
                schema: "github",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    org_id = table.Column<Guid>(type: "uuid", nullable: false),
                    delivery_id = table.Column<Guid>(type: "uuid", nullable: false),
                    @event = table.Column<string>(name: "event", type: "character varying(40)", maxLength: 40, nullable: false),
                    action = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    repository_id = table.Column<long>(type: "bigint", nullable: false),
                    repository = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: false),
                    pull_request = table.Column<int>(type: "integer", nullable: true),
                    branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    work_item_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    detail = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_webhook_deliveries", x => x.id);
                    table.CheckConstraint("ck_webhook_deliveries_attempts", "attempts >= 0");
                    table.CheckConstraint("ck_webhook_deliveries_status", "status IN ('pending', 'processed', 'ignored', 'failed')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_project_repositories_org_repository",
                schema: "github",
                table: "project_repositories",
                columns: new[] { "org_id", "repository_id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_project_repositories_done_branch",
                schema: "github",
                table: "project_repositories",
                sql: "char_length(done_branch) BETWEEN 1 AND 255");

            migrationBuilder.CreateIndex(
                name: "ix_pull_requests_link",
                schema: "github",
                table: "pull_requests",
                column: "link_id");

            migrationBuilder.CreateIndex(
                name: "ix_pull_requests_org_work_item",
                schema: "github",
                table: "pull_requests",
                columns: new[] { "org_id", "work_item_id" });

            migrationBuilder.CreateIndex(
                name: "ux_pull_requests_org_repository_number",
                schema: "github",
                table: "pull_requests",
                columns: new[] { "org_id", "repository_id", "number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_webhook_deliveries_org_id",
                schema: "github",
                table: "webhook_deliveries",
                columns: new[] { "org_id", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_webhook_deliveries_delivery_id",
                schema: "github",
                table: "webhook_deliveries",
                column: "delivery_id",
                unique: true);

            migrationBuilder.EnableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.WebhookDeliveriesTable);
            migrationBuilder.EnableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.PullRequestsTable);

            // A signed webhook finds the organization of its installation before any tenant is known (ADR-0045).
            migrationBuilder.EnableInstallationWebhookRead();
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableInstallationWebhookRead();
            migrationBuilder.DisableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.PullRequestsTable);
            migrationBuilder.DisableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.WebhookDeliveriesTable);

            migrationBuilder.DropTable(
                name: "pull_requests",
                schema: "github");

            migrationBuilder.DropTable(
                name: "webhook_deliveries",
                schema: "github");

            migrationBuilder.DropIndex(
                name: "ix_project_repositories_org_repository",
                schema: "github",
                table: "project_repositories");

            migrationBuilder.DropCheckConstraint(
                name: "ck_project_repositories_done_branch",
                schema: "github",
                table: "project_repositories");

            migrationBuilder.DropColumn(
                name: "done_branch",
                schema: "github",
                table: "project_repositories");
        }
    }
}
