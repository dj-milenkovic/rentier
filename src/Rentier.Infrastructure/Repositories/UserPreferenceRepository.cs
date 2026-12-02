using Microsoft.EntityFrameworkCore;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>Every method opens its own short-lived context (issue #222).</summary>
public sealed class UserPreferenceRepository : IUserPreferenceRepository
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public UserPreferenceRepository(IDbContextFactory<AppDbContext> dbFactory) => _dbFactory = dbFactory;

    public async Task<UserPreference?> GetAsync(string key, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.UserPreferences.FindAsync([key], ct);
    }

    public async Task SaveAsync(UserPreference preference, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var exists = await db.UserPreferences.AnyAsync(p => p.Key == preference.Key, ct);
        if (!exists)
            db.UserPreferences.Add(preference);
        else
            db.UserPreferences.Update(preference);
        await db.SaveChangesAsync(ct);
    }
}
