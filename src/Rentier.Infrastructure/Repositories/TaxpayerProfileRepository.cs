using Microsoft.EntityFrameworkCore;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>
/// Every method opens its own short-lived context (issue #222), so a read always reflects the
/// database as it is now and a save never collides with a copy cached by an earlier call.
/// </summary>
public sealed class TaxpayerProfileRepository : ITaxpayerProfileRepository
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public TaxpayerProfileRepository(IDbContextFactory<AppDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<TaxpayerProfile?> GetAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.TaxpayerProfiles.FirstOrDefaultAsync(ct);
    }

    public async Task SaveAsync(TaxpayerProfile profile, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        bool exists = await db.TaxpayerProfiles.AnyAsync(ct);
        if (!exists)
        {
            db.TaxpayerProfiles.Add(profile);
        }
        else
        {
            db.TaxpayerProfiles.Update(profile);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        await db.TaxpayerProfiles.ExecuteDeleteAsync(ct);
    }
}
