using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddReadingSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AutoPlayNextBook",
                table: "UserProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "LinkedEditionsShareMarks",
                table: "UserProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "SpoilerGuard",
                table: "UserProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "NewProfileAutoPlayNextBook",
                table: "ServerSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "NewProfileLinkedEditionsShareMarks",
                table: "ServerSettings",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "NewProfileSpoilerGuard",
                table: "ServerSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AutoPlayNextBook",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "LinkedEditionsShareMarks",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "SpoilerGuard",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "NewProfileAutoPlayNextBook",
                table: "ServerSettings");

            migrationBuilder.DropColumn(
                name: "NewProfileLinkedEditionsShareMarks",
                table: "ServerSettings");

            migrationBuilder.DropColumn(
                name: "NewProfileSpoilerGuard",
                table: "ServerSettings");
        }
    }
}
