using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rentier.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
/// <remarks>
/// Adds <c>ExchangeRateCache.FromDatedList</c>. Existing rows get <c>false</c>, so they are fetched from
/// NBS again before use: earlier versions could store the previous day's list under a date. No row is
/// deleted.
/// </remarks>
public partial class _0020_ExchangeRateCacheDatedList : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "FromDatedList",
            table: "ExchangeRateCache",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FromDatedList",
            table: "ExchangeRateCache");
    }
}
