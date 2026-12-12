using Rentier.Domain.Entities;

namespace Rentier.Application.Repositories;

public interface IMailboxRepository
{
    Task<Mailbox?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Mailbox>> GetAllAsync(CancellationToken ct = default);
    Task AddAsync(Mailbox mailbox, CancellationToken ct = default);
    /// <summary>
    /// Saves the mailbox's connection settings (host, port, username). It never writes the sync
    /// cursor, so it cannot undo a sync that finished meanwhile. When the stored connection
    /// differs, the same transaction clears the UID and UIDVALIDITY on the mailbox cursor and the
    /// UID cursors of its importers: UIDs from another inbox name different messages.
    /// </summary>
    Task UpdateAsync(Mailbox mailbox, CancellationToken ct = default);

    /// <summary>
    /// Saves <paramref name="mailbox"/>'s sync cursor, but only while the stored mailbox still has
    /// the connection the sync used. A connection edit made during the sync has already cleared
    /// the cursors, and a cursor from the old inbox must not overwrite that.
    /// </summary>
    /// <returns>False when the mailbox was deleted or its connection changed.</returns>
    Task<bool> UpdateCursorAsync(Mailbox mailbox, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
