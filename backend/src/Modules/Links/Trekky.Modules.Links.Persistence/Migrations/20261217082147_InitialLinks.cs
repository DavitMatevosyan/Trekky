using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Trekky.Persistence.Outbox;
using Trekky.Persistence.Rls;

#nullable disable

namespace Trekky.Modules.Links.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "links");

            migrationBuilder.CreateTable(
                name: "link",
                schema: "links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    org_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    from_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_key = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    from_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    to_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    to_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_key = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    to_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_link", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "outbox",
                schema: "links",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    org_id = table.Column<Guid>(type: "uuid", nullable: false),
                    event_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    envelope = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_outbox", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_link_org_to",
                schema: "links",
                table: "link",
                columns: new[] { "org_id", "to_type", "to_id", "to_key" });

            migrationBuilder.CreateIndex(
                name: "ux_link_org_pair",
                schema: "links",
                table: "link",
                columns: new[] { "org_id", "from_type", "from_id", "to_type", "to_id", "to_key" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_outbox_org_id",
                schema: "links",
                table: "outbox",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "ix_outbox_pending",
                schema: "links",
                table: "outbox",
                column: "id",
                filter: "processed_at IS NULL");

            migrationBuilder.EnableTenantRowLevelSecurity(LinksDbContext.Schema, LinksDbContext.LinksTable);
            migrationBuilder.EnableOutboxRowLevelSecurity(LinksDbContext.Schema);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DisableOutboxRowLevelSecurity(LinksDbContext.Schema);
            migrationBuilder.DisableTenantRowLevelSecurity(LinksDbContext.Schema, LinksDbContext.LinksTable);

            migrationBuilder.DropTable(
                name: "link",
                schema: "links");

            migrationBuilder.DropTable(
                name: "outbox",
                schema: "links");
        }
    }
}
