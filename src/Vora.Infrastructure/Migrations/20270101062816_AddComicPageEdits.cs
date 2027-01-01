using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddComicPageEdits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ComicPageEdits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ComicIssueId = table.Column<Guid>(type: "uuid", nullable: false),
                    PageName = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    PageWidth = table.Column<int>(type: "integer", nullable: false),
                    PageHeight = table.Column<int>(type: "integer", nullable: false),
                    Panels = table.Column<string>(type: "jsonb", nullable: true),
                    IsCredits = table.Column<bool>(type: "boolean", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComicPageEdits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComicPageEdits_MediaItems_ComicIssueId",
                        column: x => x.ComicIssueId,
                        principalTable: "MediaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ComicPageEdits_ComicIssueId_PageName_PageWidth_PageHeight",
                table: "ComicPageEdits",
                columns: new[] { "ComicIssueId", "PageName", "PageWidth", "PageHeight" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ComicPageEdits");
        }
    }
}
