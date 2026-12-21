using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NivBot.Migrations
{
    /// <inheritdoc />
    public partial class TheFracturedArchive : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Bosses",
                columns: new[] { "OsrsName", "IsRaid", "KillsPerHour", "MinimumKc", "TempleMetric", "WomMetric" },
                values: new object[] { "The Fractured Archive", true, 3.5, 5, "tfa", "the_fractured_archive" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Bosses",
                keyColumn: "OsrsName",
                keyValue: "The Fractured Archive");
        }
    }
}
