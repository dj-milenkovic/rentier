using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rentier.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
/// <remarks>
/// Issue #200. Adds <c>Mailboxes.Cursor_UidValidity</c> (the folder's IMAP UIDVALIDITY the stored
/// UIDs belong to; NULL = unknown, so existing cursors are still trusted) and a per-importer UID
/// cursor, <c>Importers.LastSyncedUid</c>. Each existing importer starts from its mailbox's current
/// UID cursor, which is exactly where its incremental sync searched before, so nothing is skipped
/// or re-scanned by the upgrade (a message held back by a failure is still retried).
/// </remarks>
public partial class _0019_ImapUidValidityAndImporterCursor : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "Cursor_UidValidity",
            table: "Mailboxes",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "LastSyncedUid",
            table: "Importers",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.Sql(
            """
            UPDATE "Importers"
            SET "LastSyncedUid" = (
                SELECT m."Cursor_LastUid"
                FROM "Mailboxes" AS m
                WHERE m."Id" = "Importers"."MailboxId")
            WHERE "MailboxId" IS NOT NULL;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Cursor_UidValidity",
            table: "Mailboxes");

        migrationBuilder.DropColumn(
            name: "LastSyncedUid",
            table: "Importers");
    }
}
