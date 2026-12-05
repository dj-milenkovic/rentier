using Rentier.Domain.Entities;

namespace Rentier.Application.Repositories;

public interface IImporterRepository
{
    Task<Importer?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Importer>> GetAllAsync(CancellationToken ct = default);
    Task AddAsync(Importer importer, CancellationToken ct = default);
    /// <summary>
    /// Saves the importer's settings. <see cref="Importer.LastSyncedUid"/> is not written from
    /// <paramref name="importer"/>, which may have been loaded before a sync moved the cursor: the
    /// stored cursor is kept, or cleared in the same statement when the stored mailbox or filters
    /// differ from the new ones.
    /// </summary>
    Task UpdateAsync(Importer importer, CancellationToken ct = default);

    /// <summary>
    /// Saves <paramref name="importer"/>'s <see cref="Importer.LastSyncedUid"/>, but only while
    /// the stored importer still has the mailbox and filters it was synced with, and the stored
    /// <paramref name="mailbox"/> still has the connection the sync used. An edit made during the
    /// sync has already cleared the cursor, and a cursor computed for the old filters or the old
    /// inbox must not overwrite that.
    /// </summary>
    /// <returns>False when the importer was deleted, or its matching settings or its mailbox's connection changed.</returns>
    Task<bool> UpdateSyncedUidAsync(Importer importer, Mailbox mailbox, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
