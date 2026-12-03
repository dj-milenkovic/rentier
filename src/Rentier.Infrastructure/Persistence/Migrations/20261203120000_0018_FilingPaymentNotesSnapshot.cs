using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rentier.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
/// <remarks>
/// Data-only: no schema change. A statement-backed filing used to read PP-OPO field 3.3 from its
/// importer's current notes at export time; from now on every filing carries its own snapshot in
/// <c>Filings.PaymentNotes</c>. This copies the importer's notes onto the existing statement-backed
/// filings (the value an export would have used), trimmed, with blank notes stored as NULL exactly as
/// <c>Filing.CreateFromIncome</c> does. Manual filings already hold their own notes and are untouched.
/// </remarks>
public partial class _0018_FilingPaymentNotesSnapshot : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            UPDATE "Filings"
            SET "PaymentNotes" = (
                SELECT NULLIF(TRIM(i."PaymentNotes", ' ' || char(9) || char(10) || char(13)), '')
                FROM "Reports" AS r
                JOIN "Importers" AS i ON i."Id" = r."ImporterId"
                WHERE r."Id" = "Filings"."ReportId")
            WHERE "ReportId" IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    /// <remarks>Nothing to undo: the snapshot is only ever read by the new export; the column stays.</remarks>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
    }
}
