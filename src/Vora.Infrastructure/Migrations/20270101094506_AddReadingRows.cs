using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddReadingRows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "SmartLists",
                columns: new[] { "Id", "ActiveEndDay", "ActiveEndMonth", "ActiveStartDay", "ActiveStartMonth", "CollectionId", "DefaultKey", "DisplayOrder", "FilterRulesJson", "LibraryIds", "MaxItems", "ShowOnHomepage", "ShowToFriends", "SortBy", "Source", "Title" },
                values: new object[,]
                {
                    { new Guid("0d9b6f2e-83a4-4c57-b1e8-45f7a9c03d61"), null, null, null, null, null, "new-from-your-favorites", 13, "{\"mediaTypes\":[\"Book\",\"Audiobook\",\"ComicIssue\"],\"days\":90}", new List<Guid>(), 20, true, true, 0, 11, "New from Your Favorites" },
                    { new Guid("29d7b4a6-e0f3-4518-a6cb-18f5937e2c04"), null, null, null, null, null, "new-comics", 16, "{\"mediaTypes\":[\"ComicIssue\"]}", new List<Guid>(), 20, true, true, 0, 8, "New Comics" },
                    { new Guid("7a42e5b9-1c60-4fd3-8e97-b3d05c6f1a28"), null, null, null, null, null, "recently-added-books", 14, "{\"mediaTypes\":[\"Book\"]}", new List<Guid>(), 20, true, true, 0, 8, "Recently Added Books" },
                    { new Guid("94e60c7f-2ab8-4d31-b05d-6fc3e81a9572"), null, null, null, null, null, "popular-books", 17, "{\"mediaTypes\":[\"Book\",\"Audiobook\"]}", new List<Guid>(), 20, true, true, 7, 8, "Popular Books" },
                    { new Guid("c5f81e03-6b2d-4a94-97c5-e0284dba7f16"), null, null, null, null, null, "new-audiobooks", 15, "{\"mediaTypes\":[\"Audiobook\"]}", new List<Guid>(), 20, true, true, 0, 8, "New Audiobooks" },
                    { new Guid("e3a8c1d2-5f47-4b69-9a0e-7c16d2b84f35"), null, null, null, null, null, "next-in-your-series", 0, "{\"mediaTypes\":[\"Book\",\"Audiobook\"]}", new List<Guid>(), 20, true, true, 0, 9, "Next in Your Series" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_MediaParts_FilePath",
                table: "MediaParts",
                column: "FilePath")
                .Annotation("Npgsql:IndexMethod", "hash");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MediaParts_FilePath",
                table: "MediaParts");

            migrationBuilder.DeleteData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("0d9b6f2e-83a4-4c57-b1e8-45f7a9c03d61"));

            migrationBuilder.DeleteData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("29d7b4a6-e0f3-4518-a6cb-18f5937e2c04"));

            migrationBuilder.DeleteData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("7a42e5b9-1c60-4fd3-8e97-b3d05c6f1a28"));

            migrationBuilder.DeleteData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("94e60c7f-2ab8-4d31-b05d-6fc3e81a9572"));

            migrationBuilder.DeleteData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("c5f81e03-6b2d-4a94-97c5-e0284dba7f16"));

            migrationBuilder.DeleteData(
                table: "SmartLists",
                keyColumn: "Id",
                keyValue: new Guid("e3a8c1d2-5f47-4b69-9a0e-7c16d2b84f35"));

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
