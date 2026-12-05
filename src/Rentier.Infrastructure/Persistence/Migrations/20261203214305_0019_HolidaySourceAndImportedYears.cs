using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rentier.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
/// <remarks>
/// Issue #197: holidays now come from the web import. <c>PublicHolidays.Source</c> records where
/// each row came from (0 = Manual, 1 = Web); every existing row becomes Manual, so a web import never
/// overwrites it. <c>HolidayImportedYears</c> lists the years already imported; it starts empty, so
/// each year a calculation needs is imported once on demand.
/// </remarks>
public partial class _0019_HolidaySourceAndImportedYears : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Source",
            table: "PublicHolidays",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "HolidayImportedYears",
            columns: table => new
            {
                Year = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_HolidayImportedYears", x => x.Year);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "HolidayImportedYears");

        migrationBuilder.DropColumn(
            name: "Source",
            table: "PublicHolidays");
    }
}
