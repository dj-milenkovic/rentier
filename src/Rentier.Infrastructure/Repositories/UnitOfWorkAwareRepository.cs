using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Rentier.Application.Interfaces;
using Rentier.Infrastructure.Persistence;

namespace Rentier.Infrastructure.Repositories;

/// <summary>
/// Shared context and commit behaviour for repositories that can take part in an
/// <see cref="IUnitOfWork"/>.
/// <list type="bullet">
/// <item><b>Standalone</b> (the DI registration): every method opens its own short-lived
/// context from <see cref="IDbContextFactory{TContext}"/> and disposes it before returning, so
/// each write commits immediately and each read reflects the database as it is now. Nothing is
/// cached between calls, so an entity loaded by one call can never be written back stale by a
/// later one (issue #119), and no context outlives its operation (issue #222).</item>
/// <item><b>Staging</b> (created by <see cref="EfUnitOfWork"/>): every method works on the unit
/// of work's shared context and only stages its writes; the unit of work commits them
/// atomically and owns the context's lifetime.</item>
/// </list>
/// </summary>
public abstract class UnitOfWorkAwareRepository
{
    private readonly IDbContextFactory<AppDbContext>? _dbFactory;
    private readonly AppDbContext? _sharedDb;

    // private protected: only Infrastructure repositories can derive, and only EfUnitOfWork
    // (via the derived types' internal ForUnitOfWork factories) can create a staging instance.
    private protected UnitOfWorkAwareRepository(IDbContextFactory<AppDbContext> dbFactory)
        => _dbFactory = dbFactory;

    private protected UnitOfWorkAwareRepository(AppDbContext sharedDb)
        => _sharedDb = sharedDb;

    /// <summary>True when owned by a unit of work, i.e. writes are staged rather than committed.</summary>
    private protected bool IsStaging => _sharedDb is not null;

    /// <summary>
    /// The context for one repository call: a fresh one that the lease disposes when standalone,
    /// the unit of work's shared one (left open) while staging. Use with <c>await using</c>.
    /// </summary>
    private protected async ValueTask<ContextLease> OpenAsync(CancellationToken ct)
        => _sharedDb is not null
            ? new ContextLease(_sharedDb, owned: false)
            : new ContextLease(await _dbFactory!.CreateDbContextAsync(ct), owned: true);

    /// <summary>Commits immediately when standalone; a no-op while staging.</summary>
    private protected Task CommitIfStandaloneAsync(AppDbContext db, CancellationToken ct)
        => IsStaging ? Task.CompletedTask : db.SaveChangesAsync(ct);

    /// <summary>A context borrowed for one repository call; disposes it only if it owns it.</summary>
    private protected readonly struct ContextLease(AppDbContext db, bool owned) : IAsyncDisposable
    {
        public AppDbContext Db { get; } = db;

        public ValueTask DisposeAsync() => owned ? Db.DisposeAsync() : ValueTask.CompletedTask;
    }

    /// <summary>
    /// The tracked entries of <typeparamref name="TEntity"/> without running DetectChanges,
    /// which would otherwise scan every tracked entity on each call. Safe for repository
    /// code because staged states are set explicitly by Add/Update/Remove/Attach.
    /// </summary>
    private protected static List<EntityEntry<TEntity>> TrackedEntriesWithoutDetectingChanges<TEntity>(AppDbContext db)
        where TEntity : class
    {
        var autoDetect = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            return db.ChangeTracker.Entries<TEntity>().ToList();
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = autoDetect;
        }
    }

    /// <summary>
    /// Stages a full update of <paramref name="entity"/> without clobbering a change already
    /// staged for the same key on the shared context:
    /// <list type="bullet">
    /// <item>staged insert: stays an insert, now carrying <paramref name="entity"/>'s values;</item>
    /// <item>staged delete: rejected — updating a row this operation is removing is a bug;</item>
    /// <item>otherwise: any stale tracked copy is replaced and the entity is marked modified.</item>
    /// </list>
    /// </summary>
    private protected static void StageUpdate<TEntity>(
        AppDbContext db, TEntity entity, Func<TEntity, bool> hasSameKey)
        where TEntity : class
    {
        var set = db.Set<TEntity>();
        var tracked = TrackedEntriesWithoutDetectingChanges<TEntity>(db).FirstOrDefault(e => hasSameKey(e.Entity));

        switch (tracked?.State)
        {
            case null:
                set.Update(entity);
                return;
            case EntityState.Deleted:
                throw new InvalidOperationException(
                    $"{typeof(TEntity).Name} is staged for deletion in this unit of work and cannot be updated.");
            case EntityState.Added:
                if (!ReferenceEquals(tracked.Entity, entity))
                {
                    tracked.State = EntityState.Detached;
                    set.Add(entity);
                }
                return;
            default:
                if (!ReferenceEquals(tracked.Entity, entity))
                    tracked.State = EntityState.Detached;
                set.Update(entity);
                return;
        }
    }

    /// <summary>
    /// Stages a change to only the named properties of <paramref name="entity"/>, so the UPDATE
    /// writes just those columns (e.g. a status change must not rewrite a report's attachment
    /// BLOB). A staged insert already carries the new values and is left as is.
    /// </summary>
    private protected static void StagePropertyUpdate<TEntity>(
        AppDbContext db,
        TEntity entity,
        Func<TEntity, bool> hasSameKey,
        params string[] propertyNames)
        where TEntity : class
    {
        var tracked = TrackedEntriesWithoutDetectingChanges<TEntity>(db).FirstOrDefault(e => hasSameKey(e.Entity));

        switch (tracked?.State)
        {
            case EntityState.Deleted:
                throw new InvalidOperationException(
                    $"{typeof(TEntity).Name} is staged for deletion in this unit of work and cannot be updated.");
            case EntityState.Added:
                if (!ReferenceEquals(tracked.Entity, entity))
                    CopyValues(tracked, entity, propertyNames, markModified: false);
                return;
            case null:
                var attached = db.Attach(entity);
                foreach (var name in propertyNames)
                    attached.Property(name).IsModified = true;
                return;
            default:
                if (ReferenceEquals(tracked.Entity, entity))
                {
                    foreach (var name in propertyNames)
                        tracked.Property(name).IsModified = true;
                }
                else
                {
                    CopyValues(tracked, entity, propertyNames, markModified: true);
                }
                return;
        }
    }

    private static void CopyValues<TEntity>(
        EntityEntry<TEntity> target, TEntity source, string[] propertyNames, bool markModified)
        where TEntity : class
    {
        foreach (var name in propertyNames)
        {
            var property = target.Property(name);
            property.CurrentValue = property.Metadata.GetGetter().GetClrValue(source);
            if (markModified)
                property.IsModified = true;
        }
    }
}
