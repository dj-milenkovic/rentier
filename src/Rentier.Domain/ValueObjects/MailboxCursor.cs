namespace Rentier.Domain.ValueObjects;

/// <summary>
/// Discriminated union representing the last-synced position in a mailbox.
/// Use <see cref="NeverSynced"/> when no sync has occurred, <see cref="SyncedTo"/> otherwise.
/// DateOnly per constitution Principle III.
/// Properties are get-only; <c>with</c> expressions on the abstract base are not possible.
/// </summary>
public abstract record MailboxCursor
{
    // Sealed to prevent external subtypes.
    private MailboxCursor() { }

    /// <summary>No sync has ever occurred for this mailbox.</summary>
    public sealed record NeverSynced : MailboxCursor
    {
        /// <summary>Singleton — never-synced cursors carry no data.</summary>
        public static readonly NeverSynced Instance = new();

        private NeverSynced() { }
    }

    /// <summary>Sync has occurred up to the given date, and optionally up to the given UID.</summary>
    /// <param name="Date">UTC calendar date of the last successful sync.</param>
    /// <param name="Uid">
    /// The highest UID any of the mailbox's importers has synced to. Informational only: each
    /// importer searches from its own <c>Importer.LastSyncedUid</c>.
    /// </param>
    /// <param name="UidValidity">
    /// The folder's IMAP <c>UIDVALIDITY</c> that the UIDs of this mailbox and its importers belong
    /// to, or null when unknown (recorded before it was tracked, or not reported by the server).
    /// When the server reports a different value, every stored UID is meaningless and the sync
    /// falls back to a date-based search.
    /// </param>
    public sealed record SyncedTo(DateOnly Date, long? Uid, long? UidValidity = null) : MailboxCursor;
}
