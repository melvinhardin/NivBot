using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NivBot.Migrations
{
    /// <inheritdoc />
    public partial class CombinedBossBadges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DiscordRoleExtraActivities",
                columns: table => new
                {
                    DiscordRoleId = table.Column<long>(type: "bigint", nullable: false),
                    ExtraActivitiesId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DiscordRoleExtraActivities", x => new { x.DiscordRoleId, x.ExtraActivitiesId });
                    table.ForeignKey(
                        name: "FK_DiscordRoleExtraActivities_Activities_ExtraActivitiesId",
                        column: x => x.ExtraActivitiesId,
                        principalTable: "Activities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DiscordRoleExtraActivities_DiscordRoles_DiscordRoleId",
                        column: x => x.DiscordRoleId,
                        principalTable: "DiscordRoles",
                        principalColumn: "DiscordRoleId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DiscordRoleExtraActivities_ExtraActivitiesId",
                table: "DiscordRoleExtraActivities",
                column: "ExtraActivitiesId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DiscordRoleExtraActivities");
        }
    }
}
