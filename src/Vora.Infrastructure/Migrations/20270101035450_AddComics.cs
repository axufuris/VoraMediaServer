using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddComics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ComicDirection",
                table: "MediaItems",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComicKind",
                table: "MediaItems",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComicNumber",
                table: "MediaItems",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComicNumberEnd",
                table: "MediaItems",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ComicReadingOrder",
                table: "MediaItems",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ComicRunId",
                table: "MediaItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ComicSeriesId",
                table: "MediaItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ComicSortNumber",
                table: "MediaItems",
                type: "numeric(12,3)",
                precision: 12,
                scale: 3,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ComicStartYear",
                table: "MediaItems",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComicVineId",
                table: "MediaItems",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ComicVolumeNumber",
                table: "MediaItems",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ComicVolumeNumberEnd",
                table: "MediaItems",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsCollectedEdition",
                table: "MediaItems",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IssueKey",
                table: "MediaItems",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeriesKey",
                table: "MediaItems",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StoryTitle",
                table: "MediaItems",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Writers",
                table: "MediaItems",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ComicRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ComicSeriesId = table.Column<Guid>(type: "uuid", nullable: false),
                    VolumeNumber = table.Column<int>(type: "integer", nullable: true),
                    StartYear = table.Column<int>(type: "integer", nullable: true),
                    Publisher = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ComicVineId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComicRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ComicRuns_MediaItems_ComicSeriesId",
                        column: x => x.ComicSeriesId,
                        principalTable: "MediaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ComicTopics",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    MatchKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ImageUrl = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComicTopics", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ComicIssueTopics",
                columns: table => new
                {
                    ComicIssueId = table.Column<Guid>(type: "uuid", nullable: false),
                    ComicTopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComicIssueTopics", x => new { x.ComicIssueId, x.ComicTopicId });
                    table.ForeignKey(
                        name: "FK_ComicIssueTopics_ComicTopics_ComicTopicId",
                        column: x => x.ComicTopicId,
                        principalTable: "ComicTopics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ComicIssueTopics_MediaItems_ComicIssueId",
                        column: x => x.ComicIssueId,
                        principalTable: "MediaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_ComicRunId_IssueKey",
                table: "MediaItems",
                columns: new[] { "ComicRunId", "IssueKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_ComicSeriesId_ComicReadingOrder",
                table: "MediaItems",
                columns: new[] { "ComicSeriesId", "ComicReadingOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_LibraryId_SeriesKey",
                table: "MediaItems",
                columns: new[] { "LibraryId", "SeriesKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ComicIssueTopics_ComicTopicId",
                table: "ComicIssueTopics",
                column: "ComicTopicId");

            migrationBuilder.CreateIndex(
                name: "IX_ComicRuns_ComicSeriesId",
                table: "ComicRuns",
                column: "ComicSeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_ComicTopics_Kind_MatchKey",
                table: "ComicTopics",
                columns: new[] { "Kind", "MatchKey" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MediaItems_ComicRuns_ComicRunId",
                table: "MediaItems",
                column: "ComicRunId",
                principalTable: "ComicRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_MediaItems_MediaItems_ComicSeriesId",
                table: "MediaItems",
                column: "ComicSeriesId",
                principalTable: "MediaItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MediaItems_ComicRuns_ComicRunId",
                table: "MediaItems");

            migrationBuilder.DropForeignKey(
                name: "FK_MediaItems_MediaItems_ComicSeriesId",
                table: "MediaItems");

            migrationBuilder.DropTable(
                name: "ComicIssueTopics");

            migrationBuilder.DropTable(
                name: "ComicRuns");

            migrationBuilder.DropTable(
                name: "ComicTopics");

            migrationBuilder.DropIndex(
                name: "IX_MediaItems_ComicRunId_IssueKey",
                table: "MediaItems");

            migrationBuilder.DropIndex(
                name: "IX_MediaItems_ComicSeriesId_ComicReadingOrder",
                table: "MediaItems");

            migrationBuilder.DropIndex(
                name: "IX_MediaItems_LibraryId_SeriesKey",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicDirection",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicKind",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicNumber",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicNumberEnd",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicReadingOrder",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicRunId",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicSeriesId",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicSortNumber",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicStartYear",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicVineId",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicVolumeNumber",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "ComicVolumeNumberEnd",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "IsCollectedEdition",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "IssueKey",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "SeriesKey",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "StoryTitle",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Writers",
                table: "MediaItems");

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("17ddede2-2de0-42b8-9b33-32708b4d29b8"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("1cca6bf0-87a6-4186-82a0-1d1efce4e6b8"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("2133070b-8810-4b2e-9514-619a682b04b1"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("4f0b2a57-9c1e-4d7a-8a35-6e2f1d90c7b4"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("58424b85-b6da-4a9c-8204-e364f1319508"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("666c043f-f0f7-47f8-810b-8b0d5afcaeb9"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("73c33c2c-1fe6-4885-875e-481a1dac5462"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("80d62ff0-9b1a-4381-a03a-2595af4b1d9d"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("ae950037-af38-4747-a566-bc9e25cb03ef"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("b6d59416-23e5-40eb-9fff-925561301eff"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("c88d6c8a-57ea-4b24-a7be-3f2638a38aca"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("dfc420d4-421c-4e14-aec4-a5bedefd2f2e"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("ebbefd92-4232-4cae-9c5d-2134943b8bf8"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("ee067d88-cd48-4382-8b05-1f75b39020eb"),
                column: "LibraryIds",
                value: new List<Guid>());
        }
    }
}
