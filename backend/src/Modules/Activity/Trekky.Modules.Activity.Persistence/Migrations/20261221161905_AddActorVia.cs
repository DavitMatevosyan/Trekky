using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trekky.Modules.Activity.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddActorVia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "actor_via",
                schema: "activity",
                table: "activity_events",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "actor_via",
                schema: "activity",
                table: "activity_events");
        }
    }
}
