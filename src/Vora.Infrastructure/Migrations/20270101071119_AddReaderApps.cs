using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddReaderApps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CanDownloadBookFiles",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EnableReaderApps",
                table: "ServerSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CanDownloadBookFiles",
                table: "AccessTemplates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ReaderAppFiles",
                columns: table => new
                {
                    MediaPartId = table.Column<Guid>(type: "uuid", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    NameFingerprint = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReaderAppFiles", x => x.MediaPartId);
                    table.ForeignKey(
                        name: "FK_ReaderAppFiles_MediaParts_MediaPartId",
                        column: x => x.MediaPartId,
                        principalTable: "MediaParts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReaderAppKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Prefix = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    KeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastUsedFrom = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReaderAppKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReaderAppKeys_UserProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReaderAppPlaces",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Document = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Progress = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Percentage = table.Column<double>(type: "double precision", nullable: false),
                    Device = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DeviceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReaderAppPlaces", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReaderAppPlaces_UserProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReaderAppFiles_Fingerprint",
                table: "ReaderAppFiles",
                column: "Fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_ReaderAppFiles_NameFingerprint",
                table: "ReaderAppFiles",
                column: "NameFingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_ReaderAppKeys_KeyHash",
                table: "ReaderAppKeys",
                column: "KeyHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReaderAppKeys_ProfileId",
                table: "ReaderAppKeys",
                column: "ProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_ReaderAppPlaces_ProfileId_Document",
                table: "ReaderAppPlaces",
                columns: new[] { "ProfileId", "Document" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReaderAppFiles");

            migrationBuilder.DropTable(
                name: "ReaderAppKeys");

            migrationBuilder.DropTable(
                name: "ReaderAppPlaces");

            migrationBuilder.DropColumn(
                name: "CanDownloadBookFiles",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "EnableReaderApps",
                table: "ServerSettings");

            migrationBuilder.DropColumn(
                name: "CanDownloadBookFiles",
                table: "AccessTemplates");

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
