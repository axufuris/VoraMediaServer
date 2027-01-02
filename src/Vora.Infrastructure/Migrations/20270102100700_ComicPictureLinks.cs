using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ComicPictureLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ComicTopicId",
                table: "CatalogLinks",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_CatalogLinks_ComicTopicId_ProviderId",
                table: "CatalogLinks",
                columns: new[] { "ComicTopicId", "ProviderId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_CatalogLinks_ComicTopics_ComicTopicId",
                table: "CatalogLinks",
                column: "ComicTopicId",
                principalTable: "ComicTopics",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CatalogLinks_ComicTopics_ComicTopicId",
                table: "CatalogLinks");

            migrationBuilder.DropIndex(
                name: "IX_CatalogLinks_ComicTopicId_ProviderId",
                table: "CatalogLinks");

            migrationBuilder.DropColumn(
                name: "ComicTopicId",
                table: "CatalogLinks");
        }
    }
}
