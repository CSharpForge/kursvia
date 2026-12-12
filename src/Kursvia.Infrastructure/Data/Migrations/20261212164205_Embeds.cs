using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kursvia.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class Embeds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Embeds",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PackageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    AllowedSites = table.Column<string>(type: "varchar(6000)", unicode: false, maxLength: 6000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LaunchCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Embeds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Embeds_Packages_PackageId",
                        column: x => x.PackageId,
                        principalTable: "Packages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Attempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmbedId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LearnerKey = table.Column<string>(type: "nvarchar(110)", maxLength: 110, nullable: false),
                    CmiJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Completion = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Success = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Score = table.Column<decimal>(type: "decimal(12,4)", precision: 12, scale: 4, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Attempts_Embeds_EmbedId",
                        column: x => x.EmbedId,
                        principalTable: "Embeds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Attempts_PackageVersions_VersionId",
                        column: x => x.VersionId,
                        principalTable: "PackageVersions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Attempts_EmbedId_UpdatedAt",
                table: "Attempts",
                columns: new[] { "EmbedId", "UpdatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Attempts_EmbedId_VersionId_LearnerKey",
                table: "Attempts",
                columns: new[] { "EmbedId", "VersionId", "LearnerKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Attempts_VersionId",
                table: "Attempts",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_Embeds_PackageId",
                table: "Embeds",
                column: "PackageId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Attempts");

            migrationBuilder.DropTable(
                name: "Embeds");
        }
    }
}
