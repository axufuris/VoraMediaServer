using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class JoinAuthorsAndSeries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<List<string>>(
                name: "WorkIds",
                table: "MediaItems",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddColumn<List<string>>(
                name: "Authors",
                table: "CatalogLinks",
                type: "text[]",
                nullable: false,
                defaultValueSql: "'{}'::text[]");

            migrationBuilder.CreateTable(
                name: "KeptApart",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    MatchKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    OtherKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KeptApart", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KeptApart_Kind_MatchKey_OtherKey",
                table: "KeptApart",
                columns: new[] { "Kind", "MatchKey", "OtherKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KeptApart");

            migrationBuilder.DropColumn(
                name: "WorkIds",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Authors",
                table: "CatalogLinks");
        }
    }
}
