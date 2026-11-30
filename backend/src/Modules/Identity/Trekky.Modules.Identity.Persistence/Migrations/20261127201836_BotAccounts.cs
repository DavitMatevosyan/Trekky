using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Trekky.Modules.Identity.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BotAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_bot",
                schema: "identity",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_bot",
                schema: "identity",
                table: "users");
        }
    }
}
