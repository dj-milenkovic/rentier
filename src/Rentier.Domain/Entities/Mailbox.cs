using System.Globalization;
using Rentier.Domain.Exceptions;
using Rentier.Domain.ValueObjects;

namespace Rentier.Domain.Entities;

/// <summary>
/// Represents an IMAP mailbox connection configuration.
/// </summary>
public sealed class Mailbox
{
    public Guid Id { get; private set; }
    public string Host { get; private set; } = string.Empty;
    public int Port { get; private set; }
    public string Username { get; private set; } = string.Empty;

    // Private backing fields persisted by EF Core via shadow properties.
    // EF Core reads/writes these directly; the Cursor property computes the union type.
#pragma warning disable CS0169, CS0649
    private DateOnly? _cursorDate;
    private long? _cursorUid;
    private long? _cursorUidValidity;
#pragma warning restore CS0169, CS0649

    /// <summary>
    /// The current synchronization position in the mailbox.
    /// Returns <see cref="MailboxCursor.SyncedTo"/> when a sync date is recorded,
    /// or <see cref="MailboxCursor.NeverSynced"/> when no sync has occurred.
    /// </summary>
    public MailboxCursor Cursor =>
        _cursorDate.HasValue
            ? new MailboxCursor.SyncedTo(_cursorDate.Value, _cursorUid, _cursorUidValidity)
            : MailboxCursor.NeverSynced.Instance;

    private Mailbox() { }

    public Mailbox(Guid id, string host, int port, string username, MailboxCursor cursor)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new DomainException("Host must not be null or whitespace");
        if (port < 1 || port > 65535)
            throw new DomainException(string.Create(CultureInfo.InvariantCulture, $"Port must be in range 1-65535, got {port}"));
        if (string.IsNullOrWhiteSpace(username))
            throw new DomainException("Username must not be null or whitespace");
        if (cursor is null) throw new DomainException("Cursor must not be null");
        Id = id;
        Host = host;
        Port = port;
        Username = username;
        UpdateCursor(cursor);
    }

    /// <summary>Number of days a brand-new mailbox looks back on its first sync.</summary>
    public const int DEFAULT_LOOKBACK_DAYS = 90;

    /// <summary>
    /// Creates a new mailbox whose cursor starts <see cref="DEFAULT_LOOKBACK_DAYS"/> days
    /// before <paramref name="today"/>.
    /// </summary>
    /// <param name="today">
    /// The current calendar date, supplied by the caller (the entity never reads the clock).
    /// Cursor dates are <b>UTC</b> calendar dates — the same convention the mailbox sync
    /// uses when it advances the cursor — so callers pass today's UTC date.
    /// </param>
    public static Mailbox Create(string host, int port, string username, DateOnly today)
    {
        var defaultStart = today.AddDays(-DEFAULT_LOOKBACK_DAYS);
        return new Mailbox(
            Guid.NewGuid(),
            host,
            port,
            username,
            new MailboxCursor.SyncedTo(defaultStart, null));
    }

    /// <summary>
    /// Updates the connection settings. A different host, port or username can be a different
    /// inbox, whose UIDs (and UIDVALIDITY) say nothing about the old one, so the cursor's UID and
    /// UIDVALIDITY are cleared; its date is kept. The importers' UID cursors must be cleared with
    /// it (the repository does that when it saves the change).
    /// </summary>
    public void UpdateDetails(string host, int port, string username)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new DomainException("Host must not be null or whitespace");
        if (port < 1 || port > 65535)
            throw new DomainException(string.Create(CultureInfo.InvariantCulture, $"Port must be in range 1-65535, got {port}"));
        if (string.IsNullOrWhiteSpace(username))
            throw new DomainException("Username must not be null or whitespace");

        if (!IsConnection(host, port, username))
        {
            _cursorUid = null;
            _cursorUidValidity = null;
        }

        Host = host;
        Port = port;
        Username = username;
    }

    /// <summary>
    /// Whether the mailbox connects to <paramref name="host"/>, <paramref name="port"/> and
    /// <paramref name="username"/>. Compared exactly: a case-only change counts as a new
    /// connection, which costs one catch-up search but never trusts a cursor it should not.
    /// </summary>
    public bool IsConnection(string host, int port, string username) =>
        string.Equals(Host, host, StringComparison.Ordinal)
        && Port == port
        && string.Equals(Username, username, StringComparison.Ordinal);

    public void UpdateCursor(MailboxCursor cursor)
    {
        if (cursor is null) throw new DomainException("Cursor must not be null");
        (_cursorDate, _cursorUid, _cursorUidValidity) = cursor switch
        {
            MailboxCursor.NeverSynced => ((DateOnly?)null, (long?)null, (long?)null),
            MailboxCursor.SyncedTo s => (s.Date, s.Uid, s.UidValidity),
            _ => throw new DomainException("Unknown MailboxCursor subtype")
        };
    }
}
