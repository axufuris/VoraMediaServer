using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddBooksToWatchlist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserWatchlistItems_ProfileId_ExternalId_ProviderId",
                table: "UserWatchlistItems");

            migrationBuilder.AddColumn<string>(
                name: "Author",
                table: "UserWatchlistItems",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserWatchlistItems_ProfileId_Type_ExternalId_ProviderId",
                table: "UserWatchlistItems",
                columns: new[] { "ProfileId", "Type", "ExternalId", "ProviderId" },
                unique: true,
                filter: "\"ExternalId\" <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM \"UserWatchlistItems\" WHERE \"Type\" IN ('EBook', 'Audiobook');");

            migrationBuilder.DropIndex(
                name: "IX_UserWatchlistItems_ProfileId_Type_ExternalId_ProviderId",
                table: "UserWatchlistItems");

            migrationBuilder.DropColumn(
                name: "Author",
                table: "UserWatchlistItems");

            migrationBuilder.CreateIndex(
                name: "IX_UserWatchlistItems_ProfileId_ExternalId_ProviderId",
                table: "UserWatchlistItems",
                columns: new[] { "ProfileId", "ExternalId", "ProviderId" },
                unique: true);
        }
    }
}
