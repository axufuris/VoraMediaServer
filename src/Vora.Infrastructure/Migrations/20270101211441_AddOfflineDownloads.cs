using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOfflineDownloads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BestOfflineQuality",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CanSaveOffline",
                table: "Users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "OfflineDays",
                table: "ServerSettings",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<string>(
                name: "OfflineKey",
                table: "ClientDevices",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BestOfflineQuality",
                table: "AccessTemplates",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CanSaveOffline",
                table: "AccessTemplates",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "OfflineEntries",
                columns: table => new
                {
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<Guid>(type: "uuid", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfflineEntries", x => new { x.ProfileId, x.Key });
                    table.ForeignKey(
                        name: "FK_OfflineEntries_UserProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfflineEntries_ReceivedAt",
                table: "OfflineEntries",
                column: "ReceivedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OfflineEntries");

            migrationBuilder.DropColumn(
                name: "BestOfflineQuality",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "CanSaveOffline",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "OfflineDays",
                table: "ServerSettings");

            migrationBuilder.DropColumn(
                name: "OfflineKey",
                table: "ClientDevices");

            migrationBuilder.DropColumn(
                name: "BestOfflineQuality",
                table: "AccessTemplates");

            migrationBuilder.DropColumn(
                name: "CanSaveOffline",
                table: "AccessTemplates");

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("09a78a2c-6038-4f29-808f-1d36b91b0c89"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("0d9b6f2e-83a4-4c57-b1e8-45f7a9c03d61"),
                column: "LibraryIds",
                value: new List<Guid>());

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
                keyValue: new Guid("2427a654-a87d-4e8c-9b7a-448dbece73a2"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("29d7b4a6-e0f3-4518-a6cb-18f5937e2c04"),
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
                keyValue: new Guid("76778eef-6e15-4af8-8054-ea06eb7d9610"),
                column: "LibraryIds",
                value: new List<Guid>());

            migrationBuilder.UpdateData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("7a42e5b9-1c60-4fd3-8e97-b3d05c6f1a28"),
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
                keyValue: new Guid("94e60c7f-2ab8-4d31-b05d-6fc3e81a9572"),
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
                keyValue: new Guid("c5f81e03-6b2d-4a94-97c5-e0284dba7f16"),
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
                keyValue: new Guid("e3a8c1d2-5f47-4b69-9a0e-7c16d2b84f35"),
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
