using Microsoft.EntityFrameworkCore;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>
/// Every method opens its own short-lived context (issue #222): an entity read by one call is
/// detached when it returns, so a later update or delete always starts from the current row.
/// </summary>
public sealed class MailboxRepository : IMailboxRepository
{
    // The cursor's backing fields, mapped in MailboxConfiguration.
    private const string CursorDate = "_cursorDate";
    private const string CursorUid = "_cursorUid";
    private const string CursorUidValidity = "_cursorUidValidity";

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
        ArgumentNullException.ThrowIfNull(mailbox);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var id = mailbox.Id;
        var host = mailbox.Host;
        var port = mailbox.Port;
        var username = mailbox.Username;

        // Both statements compare against the stored connection, not the copy the edit started
        // from, and run in one transaction, so a sync cannot save a cursor in between. The
        // importers go first: the second statement changes the connection they are compared to.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.Importers
            .Where(i => i.MailboxId == id
                && db.Mailboxes.Any(m => m.Id == id
                    && (m.Host != host || m.Port != port || m.Username != username)))
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.LastSyncedUid, (long?)null), ct);

        await db.Mailboxes
            .Where(m => m.Id == id)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => EF.Property<long?>(m, CursorUid), m =>
                    m.Host != host || m.Port != port || m.Username != username
                        ? null
                        : EF.Property<long?>(m, CursorUid))
                .SetProperty(m => EF.Property<long?>(m, CursorUidValidity), m =>
                    m.Host != host || m.Port != port || m.Username != username
                        ? null
                        : EF.Property<long?>(m, CursorUidValidity))
                .SetProperty(m => m.Host, host)
                .SetProperty(m => m.Port, port)
                .SetProperty(m => m.Username, username),
                ct);

        await tx.CommitAsync(ct);
    }

    public async Task<bool> UpdateCursorAsync(Mailbox mailbox, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var (date, uid, uidValidity) = mailbox.Cursor switch
        {
            MailboxCursor.SyncedTo s => ((DateOnly?)s.Date, s.Uid, s.UidValidity),
            _ => ((DateOnly?)null, (long?)null, (long?)null),
        };
        var host = mailbox.Host;
        var port = mailbox.Port;
        var username = mailbox.Username;

        var updated = await db.Mailboxes
            .Where(m => m.Id == mailbox.Id && m.Host == host && m.Port == port && m.Username == username)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => EF.Property<DateOnly?>(m, CursorDate), date)
                .SetProperty(m => EF.Property<long?>(m, CursorUid), uid)
                .SetProperty(m => EF.Property<long?>(m, CursorUidValidity), uidValidity),
                ct);
        return updated > 0;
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
