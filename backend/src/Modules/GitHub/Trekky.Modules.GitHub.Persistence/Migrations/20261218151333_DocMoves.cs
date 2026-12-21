using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trekky.Modules.GitHub.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocMoves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "previous_path",
                schema: "github",
                table: "doc_submissions",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_doc_submissions_link_previous_path",
                schema: "github",
                table: "doc_submissions",
                columns: new[] { "link_id", "previous_path" },
                filter: "previous_path IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_doc_submissions_link_previous_path",
                schema: "github",
                table: "doc_submissions");

            migrationBuilder.DropColumn(
                name: "previous_path",
                schema: "github",
                table: "doc_submissions");
        }
    }
}
