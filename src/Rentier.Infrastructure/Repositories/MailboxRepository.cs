using Microsoft.EntityFrameworkCore;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>
/// Every method opens its own short-lived context (issue #222): an entity read by one call is
/// detached when it returns, so a later update or delete always starts from the current row.
/// </summary>
public sealed class MailboxRepository : IMailboxRepository
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public MailboxRepository(IDbContextFactory<AppDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<Mailbox?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.Mailboxes.FindAsync([id], ct);
    }

    public async Task<IReadOnlyList<Mailbox>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var list = await db.Mailboxes.AsNoTracking().ToListAsync(ct);
        return list.AsReadOnly();
    }

    public async Task AddAsync(Mailbox mailbox, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Mailboxes.Add(mailbox);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Mailbox mailbox, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        db.Mailboxes.Update(mailbox);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.Mailboxes.FindAsync([id], ct);
        if (entity is not null)
        {
            db.Mailboxes.Remove(entity);
            await db.SaveChangesAsync(ct);
        }
    }
}
