using Microsoft.EntityFrameworkCore;
using Rentier.Application.Interfaces;

namespace Rentier.Infrastructure.Persistence;

internal sealed class EfUnitOfWorkFactory : IUnitOfWorkFactory
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public EfUnitOfWorkFactory(IDbContextFactory<AppDbContext> dbFactory) => _dbFactory = dbFactory;

    // Each unit of work gets its own context and owns it: disposing the unit of work disposes
    // the context. Never resolved from DI, which would let the root container keep it (#222).
    public IUnitOfWork Create() => new EfUnitOfWork(_dbFactory.CreateDbContext());
}
