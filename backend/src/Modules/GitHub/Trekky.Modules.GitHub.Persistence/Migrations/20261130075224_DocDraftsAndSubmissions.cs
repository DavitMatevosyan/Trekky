using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Trekky.Persistence.Rls;

#nullable disable

namespace Trekky.Modules.GitHub.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocDraftsAndSubmissions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "doc_drafts",
                schema: "github",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    org_id = table.Column<Guid>(type: "uuid", nullable: false),
                    link_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<long>(type: "bigint", nullable: false),
                    docs_path = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    path = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    base_blob_sha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    content = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitting_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_doc_drafts", x => x.id);
                    table.ForeignKey(
                        name: "fk_doc_drafts_project_repositories_link_id",
                        column: x => x.link_id,
                        principalSchema: "github",
                        principalTable: "project_repositories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "doc_submissions",
                schema: "github",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    org_id = table.Column<Guid>(type: "uuid", nullable: false),
                    link_id = table.Column<Guid>(type: "uuid", nullable: false),
                    project_id = table.Column<Guid>(type: "uuid", nullable: false),
                    repository_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    path = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    pull_request_number = table.Column<int>(type: "integer", nullable: false),
                    pull_request_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    checks_readable = table.Column<bool>(type: "boolean", nullable: false),
                    status_checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_doc_submissions", x => x.id);
                    table.CheckConstraint("ck_doc_submissions_pull_request_number", "pull_request_number > 0");
                    table.ForeignKey(
                        name: "fk_doc_submissions_project_repositories_link_id",
                        column: x => x.link_id,
                        principalSchema: "github",
                        principalTable: "project_repositories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_doc_drafts_org",
                schema: "github",
                table: "doc_drafts",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "ux_doc_drafts_link_user_path",
                schema: "github",
                table: "doc_drafts",
                columns: new[] { "link_id", "user_id", "path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_doc_submissions_link_path",
                schema: "github",
                table: "doc_submissions",
                columns: new[] { "link_id", "path" });

            migrationBuilder.CreateIndex(
                name: "ix_doc_submissions_org",
                schema: "github",
                table: "doc_submissions",
                column: "org_id");

            migrationBuilder.EnableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.DocDraftsTable);
            migrationBuilder.EnableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.DocSubmissionsTable);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.DocSubmissionsTable);
            migrationBuilder.DisableTenantRowLevelSecurity(GitHubDbContext.Schema, GitHubDbContext.DocDraftsTable);

            migrationBuilder.DropTable(
                name: "doc_drafts",
                schema: "github");

            migrationBuilder.DropTable(
                name: "doc_submissions",
                schema: "github");
        }
    }
}
