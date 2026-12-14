using System.Globalization;
using Microsoft.Data.Sqlite;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;

namespace Rentier.Infrastructure.Tests.Migrations;

/// <summary>
/// Inserts Mailboxes and Importers rows with the column set they had before migration 0019
/// (no <c>Cursor_UidValidity</c>, no <c>LastSyncedUid</c>). The current EF model includes those
/// columns, so seeding an older baseline through EF would fail.
/// </summary>
internal static class PreImporterCursorRows
{
    // EF Core stores Guid as upper-case TEXT on SQLite; match it so joins in data migrations work.
    private static string Text(Guid id) => id.ToString("D").ToUpperInvariant();

    public static async Task InsertMailboxAsync(SqliteConnection conn, Mailbox mailbox)
    {
        var (date, uid) = mailbox.Cursor switch
        {
            MailboxCursor.SyncedTo s => (s.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s.Uid),
            _ => (null, (long?)null),
        };

        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO Mailboxes (Id, Host, Port, Username, Cursor_LastSyncDate, Cursor_LastUid) " +
            "VALUES (@id, @host, @port, @user, @date, @uid)";
        cmd.Parameters.AddWithValue("@id", Text(mailbox.Id));
        cmd.Parameters.AddWithValue("@host", mailbox.Host);
        cmd.Parameters.AddWithValue("@port", mailbox.Port);
        cmd.Parameters.AddWithValue("@user", mailbox.Username);
        cmd.Parameters.AddWithValue("@date", (object?)date ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@uid", (object?)uid ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    public static async Task InsertImporterAsync(SqliteConnection conn, Importer importer)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT INTO Importers (Id, DisplayName, ReportType, TaxpayerProfileId, MailboxId, " +
            "FromFilter, SubjectFilter, AttachmentRegex, PaymentNotes) " +
            "VALUES (@id, @name, @type, @profile, @mailbox, @from, @subject, @regex, @notes)";
        cmd.Parameters.AddWithValue("@id", Text(importer.Id));
        cmd.Parameters.AddWithValue("@name", importer.DisplayName);
        cmd.Parameters.AddWithValue("@type", (int)importer.ReportType);
        cmd.Parameters.AddWithValue("@profile",
            importer.TaxpayerProfileId is { } profileId ? Text(profileId) : DBNull.Value);
        cmd.Parameters.AddWithValue("@mailbox",
            importer.MailboxId is { } mailboxId ? Text(mailboxId) : DBNull.Value);
        cmd.Parameters.AddWithValue("@from", importer.FromFilter);
        cmd.Parameters.AddWithValue("@subject", importer.SubjectFilter);
        cmd.Parameters.AddWithValue("@regex", importer.AttachmentRegex);
        cmd.Parameters.AddWithValue("@notes", importer.PaymentNotes);
        await cmd.ExecuteNonQueryAsync();
    }
}
