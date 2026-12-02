---
name: ef-core
description: >
  Entity Framework Core best practices for DbContext design, queries, change
  tracking, and migrations. Make sure to use this skill when touching AppDbContext,
  entity configurations, repository implementations, LINQ-to-entities queries, value
  converters, or when adding EF Core migrations in Rentier.Infrastructure — even for
  "just a small query change".
---

# Entity Framework Core Best Practices

Apply these practices when working with Entity Framework Core. Rentier uses
**EF Core 10 + SQLite**; migrations are forward-only — add a new migration, never
edit a shipped one.

## Data Context Design

- Keep DbContext classes focused and cohesive
- Use constructor injection for configuration options
- Override OnModelCreating for fluent API configuration
- Separate entity configurations using IEntityTypeConfiguration
- Consider using DbContextFactory pattern for console apps or tests

## DbContext Lifetime in Rentier (issue #222)

Rentier is a desktop app: there is no request scope, and most services are resolved from the
root container, which is never disposed and keeps every disposable it creates. So:

- **Never inject `AppDbContext`.** Only `IDbContextFactory<AppDbContext>` is registered:
  `AddDbContextFactory` also registers the context itself (scoped), so
  `InfrastructureServiceExtensions` removes it with `RemoveAll<AppDbContext>()`. Three guards:
  `DbContextInjectionTests` fails on a public constructor in any production assembly that takes
  `AppDbContext`; the app builds its container with `CompositionRoot.ServiceProviderOptions`
  (`ValidateScopes` + `ValidateOnBuild`), so such a type fails at startup; and
  `CompositionRootValidationTests` builds the real container that way in every test run.
- **One context per repository call**: `await using var db = await _dbFactory.CreateDbContextAsync(ct);`
  at the top of each method. Each call starts with an empty change tracker, so a read always
  reflects the database now and a write never saves a stale cached copy (issue #119). Do not
  add `ChangeTracker.Clear()` guards; they are unnecessary by construction.
- An entity returned by a repository is **detached**. To save changes, pass it back to the
  repository's `UpdateAsync` (which attaches it to a fresh context); never rely on a context
  remembering what an earlier call loaded.
- **Atomic multi-write operations** go through `IUnitOfWorkFactory`. `EfUnitOfWork` owns one
  context (created through the factory) shared by repositories created with
  `XRepository.ForUnitOfWork(db)`; in that mode `UnitOfWorkAwareRepository.OpenAsync` lends the
  shared context and writes are only staged until `SaveChangesAsync`.

## Entity Design

- Use meaningful primary keys (consider natural vs surrogate keys)
- Implement proper relationships (one-to-one, one-to-many, many-to-many)
- Use data annotations or fluent API for constraints and validations
- Implement appropriate navigational properties
- Consider using owned entity types for value objects

## Performance

- Use AsNoTracking() for read-only queries
- Implement pagination for large result sets with Skip() and Take()
- Use Include() to eager load related entities when needed
- Consider projection (Select) to retrieve only required fields
- Use compiled queries for frequently executed queries
- Avoid N+1 query problems by properly including related data

## Migrations

- Create small, focused migrations
- Name migrations descriptively
- Verify migration SQL scripts before applying to production
- Consider using migration bundles for deployment
- Add data seeding through migrations when appropriate

## Querying

- Use IQueryable judiciously and understand when queries execute
- Prefer strongly-typed LINQ queries over raw SQL
- Use appropriate query operators (Where, OrderBy, GroupBy)
- Consider database functions for complex operations
- Implement specifications pattern for reusable queries

## Change Tracking & Saving

- Use appropriate change tracking strategies
- Batch your SaveChanges() calls
- Implement concurrency control for multi-user scenarios
- Consider using transactions for multiple operations
- Use appropriate DbContext lifetimes (in Rentier: one per repository call, see above)

## Security

- Avoid SQL injection by using parameterized queries
- Implement appropriate data access permissions
- Be careful with raw SQL queries
- Consider data encryption for sensitive information
- Use migrations to manage database user permissions

## Testing

- Use in-memory database provider for unit tests
- Create separate testing contexts with SQLite for integration tests
- Mock DbContext and DbSet for pure unit tests
- Test migrations in isolated environments
- Consider snapshot testing for model changes

When reviewing EF Core code, identify violations of these practices and suggest concrete fixes.