using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NivBot.Migrations
{
    /// <inheritdoc />
    public partial class RemoveRoleProgressNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RoleProgressNotices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RoleProgressNotices",
                columns: table => new
                {
                    GoodplaceUserId = table.Column<int>(type: "integer", nullable: false),
                    DiscordRoleId = table.Column<long>(type: "bigint", nullable: false),
                    NotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoleProgressNotices", x => new { x.GoodplaceUserId, x.DiscordRoleId });
                    table.ForeignKey(
                        name: "FK_RoleProgressNotices_DiscordRoles_DiscordRoleId",
                        column: x => x.DiscordRoleId,
                        principalTable: "DiscordRoles",
                        principalColumn: "DiscordRoleId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RoleProgressNotices_GoodplaceUsers_GoodplaceUserId",
                        column: x => x.GoodplaceUserId,
                        principalTable: "GoodplaceUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RoleProgressNotices_DiscordRoleId",
                table: "RoleProgressNotices",
                column: "DiscordRoleId");
        }
    }
}
