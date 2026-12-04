using Rentier.Domain.Entities;

namespace Rentier.Application.Repositories;

public interface IImporterRepository
{
    Task<Importer?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<Importer>> GetAllAsync(CancellationToken ct = default);
    Task AddAsync(Importer importer, CancellationToken ct = default);
    Task UpdateAsync(Importer importer, CancellationToken ct = default);

    /// <summary>
    /// Saves <paramref name="importer"/>'s <see cref="Importer.LastSyncedUid"/>, but only while
    /// the stored importer still has the mailbox and filters it was synced with. An edit made
    /// during the sync has already cleared the cursor, and a cursor computed for the old filters
    /// must not overwrite that.
    /// </summary>
    /// <returns>False when the importer was deleted or its matching settings changed.</returns>
    Task<bool> UpdateSyncedUidAsync(Importer importer, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
