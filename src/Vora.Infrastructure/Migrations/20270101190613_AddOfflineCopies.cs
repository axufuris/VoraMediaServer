using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vora.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOfflineCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "OfflineCopyLimitGb",
                table: "ServerSettings",
                type: "integer",
                nullable: false,
                defaultValue: 50);

            migrationBuilder.CreateTable(
                name: "OfflineCopies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaItemId = table.Column<Guid>(type: "uuid", nullable: false),
                    MediaPartId = table.Column<Guid>(type: "uuid", nullable: false),
                    Quality = table.Column<int>(type: "integer", nullable: false),
                    SourceVersion = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    EstimatedBytes = table.Column<long>(type: "bigint", nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    Problem = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfflineCopies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OfflineCopyRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OfflineCopyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClientDeviceId = table.Column<Guid>(type: "uuid", nullable: true),
                    RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CollectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfflineCopyRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfflineCopyRequests_ClientDevices_ClientDeviceId",
                        column: x => x.ClientDeviceId,
                        principalTable: "ClientDevices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OfflineCopyRequests_OfflineCopies_OfflineCopyId",
                        column: x => x.OfflineCopyId,
                        principalTable: "OfflineCopies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OfflineCopyRequests_UserProfiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "UserProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OfflineCopies_MediaPartId_Quality_SourceVersion",
                table: "OfflineCopies",
                columns: new[] { "MediaPartId", "Quality", "SourceVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OfflineCopyRequests_ClientDeviceId",
                table: "OfflineCopyRequests",
                column: "ClientDeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_OfflineCopyRequests_OfflineCopyId_ProfileId_ClientDeviceId",
                table: "OfflineCopyRequests",
                columns: new[] { "OfflineCopyId", "ProfileId", "ClientDeviceId" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_OfflineCopyRequests_ProfileId",
                table: "OfflineCopyRequests",
                column: "ProfileId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OfflineCopyRequests");

            migrationBuilder.DropTable(
                name: "OfflineCopies");

            migrationBuilder.DropColumn(
                name: "OfflineCopyLimitGb",
                table: "ServerSettings");
        }
    }
}
