using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NivBot.Migrations
{
    /// <inheritdoc />
    public partial class BossTaskExtraActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExtraActivityId",
                table: "GoodplaceActivityTasks",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GoodplaceActivityTasks_ExtraActivityId",
                table: "GoodplaceActivityTasks",
                column: "ExtraActivityId");

            migrationBuilder.AddForeignKey(
                name: "FK_GoodplaceActivityTasks_Activities_ExtraActivityId",
                table: "GoodplaceActivityTasks",
                column: "ExtraActivityId",
                principalTable: "Activities",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_GoodplaceActivityTasks_Activities_ExtraActivityId",
                table: "GoodplaceActivityTasks");

            migrationBuilder.DropIndex(
                name: "IX_GoodplaceActivityTasks_ExtraActivityId",
                table: "GoodplaceActivityTasks");

            migrationBuilder.DropColumn(
                name: "ExtraActivityId",
                table: "GoodplaceActivityTasks");
        }
    }
}
