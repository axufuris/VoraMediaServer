using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAudiobooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AllowedBookRatings",
                table: "UserProfiles",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "AllowedComicRatings",
                table: "UserProfiles",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ReadingJson",
                table: "PreservedUserMediaData",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultAgeRating",
                table: "MediaLibraries",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Asin",
                table: "MediaItems",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Authors",
                table: "MediaItems",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FolderPath",
                table: "MediaItems",
                type: "character varying(1024)",
                maxLength: 1024,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Format",
                table: "MediaItems",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAbridged",
                table: "MediaItems",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Isbn",
                table: "MediaItems",
                type: "character varying(13)",
                maxLength: 13,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Language",
                table: "MediaItems",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "LengthSeconds",
                table: "MediaItems",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Narrators",
                table: "MediaItems",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OpenLibraryWorkId",
                table: "MediaItems",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PageCount",
                table: "MediaItems",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Publisher",
                table: "MediaItems",
                type: "character varying(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SeriesId",
                table: "MediaItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SeriesPosition",
                table: "MediaItems",
                type: "numeric(8,2)",
                precision: 8,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Subtitle",
                table: "MediaItems",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "WorkId",
                table: "MediaItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkLinkSource",
                table: "MediaItems",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BookSeries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    MatchKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Overview = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookSeries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BookWorks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    MatchKey = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookWorks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MediaChapters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    StartSeconds = table.Column<double>(type: "double precision", nullable: false),
                    EndSeconds = table.Column<double>(type: "double precision", nullable: false),
                    Source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MediaChapters", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MediaChapters_MediaItems_MediaItemId",
                        column: x => x.MediaItemId,
                        principalTable: "MediaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReadingHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastReadAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsClosed = table.Column<bool>(type: "boolean", nullable: false),
                    Progress = table.Column<double>(type: "double precision", nullable: false),
                    DeviceName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReadingHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReadingHistory_MediaItems_MediaItemId",
                        column: x => x.MediaItemId,
                        principalTable: "MediaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReadingHistory_UserProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserAnnotations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    PositionSeconds = table.Column<double>(type: "double precision", nullable: true),
                    Locator = table.Column<string>(type: "text", nullable: true),
                    PageIndex = table.Column<int>(type: "integer", nullable: true),
                    QuotedText = table.Column<string>(type: "text", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: true),
                    Color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAnnotations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserAnnotations_MediaItems_MediaItemId",
                        column: x => x.MediaItemId,
                        principalTable: "MediaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserAnnotations_UserProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserReadingStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    PositionSeconds = table.Column<double>(type: "double precision", nullable: true),
                    Locator = table.Column<string>(type: "text", nullable: true),
                    PageIndex = table.Column<int>(type: "integer", nullable: true),
                    Progress = table.Column<double>(type: "double precision", nullable: false),
                    IsFinished = table.Column<bool>(type: "boolean", nullable: false),
                    TimesFinished = table.Column<int>(type: "integer", nullable: false),
                    IsHiddenFromContinue = table.Column<bool>(type: "boolean", nullable: false),
                    PlaybackSpeed = table.Column<double>(type: "double precision", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastReadAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserReadingStates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserReadingStates_MediaItems_MediaItemId",
                        column: x => x.MediaItemId,
                        principalTable: "MediaItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserReadingStates_UserProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_Asin",
                table: "MediaItems",
                column: "Asin");

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_Isbn",
                table: "MediaItems",
                column: "Isbn");

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_SeriesId",
                table: "MediaItems",
                column: "SeriesId");

            migrationBuilder.CreateIndex(
                name: "IX_MediaItems_WorkId",
                table: "MediaItems",
                column: "WorkId");

            migrationBuilder.CreateIndex(
                name: "IX_BookSeries_MatchKey",
                table: "BookSeries",
                column: "MatchKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookWorks_MatchKey",
                table: "BookWorks",
                column: "MatchKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MediaChapters_MediaItemId_Position",
                table: "MediaChapters",
                columns: new[] { "MediaItemId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_ReadingHistory_MediaItemId",
                table: "ReadingHistory",
                column: "MediaItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ReadingHistory_ProfileId_LastReadAt",
                table: "ReadingHistory",
                columns: new[] { "ProfileId", "LastReadAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ReadingHistory_ProfileId_MediaItemId",
                table: "ReadingHistory",
                columns: new[] { "ProfileId", "MediaItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_UserAnnotations_MediaItemId",
                table: "UserAnnotations",
                column: "MediaItemId");

            migrationBuilder.CreateIndex(
                name: "IX_UserAnnotations_ProfileId_MediaItemId",
                table: "UserAnnotations",
                columns: new[] { "ProfileId", "MediaItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_UserReadingStates_MediaItemId",
                table: "UserReadingStates",
                column: "MediaItemId");

            migrationBuilder.CreateIndex(
                name: "IX_UserReadingStates_ProfileId_LastReadAt",
                table: "UserReadingStates",
                columns: new[] { "ProfileId", "LastReadAt" });

            migrationBuilder.CreateIndex(
                name: "IX_UserReadingStates_ProfileId_MediaItemId",
                table: "UserReadingStates",
                columns: new[] { "ProfileId", "MediaItemId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MediaItems_BookSeries_SeriesId",
                table: "MediaItems",
                column: "SeriesId",
                principalTable: "BookSeries",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_MediaItems_BookWorks_WorkId",
                table: "MediaItems",
                column: "WorkId",
                principalTable: "BookWorks",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MediaItems_BookSeries_SeriesId",
                table: "MediaItems");

            migrationBuilder.DropForeignKey(
                name: "FK_MediaItems_BookWorks_WorkId",
                table: "MediaItems");

            migrationBuilder.DropTable(
                name: "BookSeries");

            migrationBuilder.DropTable(
                name: "BookWorks");

            migrationBuilder.DropTable(
                name: "MediaChapters");

            migrationBuilder.DropTable(
                name: "ReadingHistory");

            migrationBuilder.DropTable(
                name: "UserAnnotations");

            migrationBuilder.DropTable(
                name: "UserReadingStates");

            migrationBuilder.DropIndex(
                name: "IX_MediaItems_Asin",
                table: "MediaItems");

            migrationBuilder.DropIndex(
                name: "IX_MediaItems_Isbn",
                table: "MediaItems");

            migrationBuilder.DropIndex(
                name: "IX_MediaItems_SeriesId",
                table: "MediaItems");

            migrationBuilder.DropIndex(
                name: "IX_MediaItems_WorkId",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "AllowedBookRatings",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "AllowedComicRatings",
                table: "UserProfiles");

            migrationBuilder.DropColumn(
                name: "ReadingJson",
                table: "PreservedUserMediaData");

            migrationBuilder.DropColumn(
                name: "DefaultAgeRating",
                table: "MediaLibraries");

            migrationBuilder.DropColumn(
                name: "Asin",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Authors",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "FolderPath",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Format",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "IsAbridged",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Isbn",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Language",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "LengthSeconds",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Narrators",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "OpenLibraryWorkId",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "PageCount",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Publisher",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "SeriesId",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "SeriesPosition",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "Subtitle",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "WorkId",
                table: "MediaItems");

            migrationBuilder.DropColumn(
                name: "WorkLinkSource",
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
