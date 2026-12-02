using Microsoft.EntityFrameworkCore;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>
/// Every method opens its own short-lived context (issue #222): an entity read by one call is
/// detached when it returns, so a later update or delete always starts from the current row.
/// </summary>
public sealed class ImporterRepository : IImporterRepository
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public ImporterRepository(IDbContextFactory<AppDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<Importer?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.Importers.FindAsync([id], ct);
    }

    public async Task<IReadOnlyList<Importer>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var list = await db.Importers.AsNoTracking().ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task AddAsync(Importer importer, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Importers.Add(importer);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Importer importer, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Importers.Update(importer);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Importers.FindAsync([id], ct);
        if (entity is not null)
        {
            db.Importers.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }
}
