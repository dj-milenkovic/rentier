---
name: ef-core
description: >
  EF Core 10 + SQLite rules exactly as Rentier uses them: context lifetime (IDbContextFactory,
  one context per repository call), standalone vs unit-of-work repositories, tracking and
  update patterns, ExecuteUpdate/ExecuteDelete limits, SQLite decimal/date handling, entity
  configuration, startup migrations, and package pinning. Make sure to use this skill when
  touching AppDbContext, an IEntityTypeConfiguration, a repository implementation, a
  LINQ-to-entities query, a value converter, IUnitOfWork/EfUnitOfWork, DatabaseInitializer, or
  when adding an EF Core migration in Rentier.Infrastructure — even for "just a small query
  change". For writing the tests that cover this code, use rentier-integration-tests.
---

# EF Core in Rentier (EF Core 10 + SQLite, desktop app)

Rentier is a **single-user desktop app** with a **local SQLite file**, built with **Clean
Architecture**. Much generic EF Core advice assumes a web API with a request scope, a database
server and a DBA. Where that advice conflicts with this file, this file wins. The reason is
given next to each rule; keep it when you change the rule.

## 1. Where EF Core lives

- EF Core is referenced **only** by `Rentier.Infrastructure`. Application declares repository
  interfaces (`Rentier.Application/Repositories/`) and `IUnitOfWork`/`IUnitOfWorkFactory`;
  Infrastructure implements them.
- **Keep the repositories.** "DbContext is already a repository, inject it into handlers" does
  not apply here: handlers live in Application, which must not reference EF Core. Repositories
  also own real rules (staging vs standalone, BLOB-safe updates, stale-write protection).
- Repositories return **Domain entities** or Application DTOs, never `IQueryable`, never an
  EF type. A filter, sort or paging option is a method parameter (see `FilingColumnFilter`,
  `FilingSortColumn`), translated to LINQ inside the repository.

## 2. Context lifetime: one short-lived context per operation

The desktop app resolves most services from the **root DI container, which is never
disposed** and keeps every disposable it creates. A context injected into a long-lived service
leaks for the whole session (#222) and serves stale tracked rows (#119).

- Registration is `services.AddDbContextFactory<AppDbContext>(...)` followed by
  `services.RemoveAll<AppDbContext>()`: `AddDbContextFactory` also registers the context itself
  as scoped, and the root would keep any instance resolved from it. **Never inject
  `AppDbContext`**; take `IDbContextFactory<AppDbContext>`. Not pooled on purpose: a desktop
  app opens a few contexts per user action, so pooling saves nothing next to SQLite I/O.
- Three guards enforce this; keep them all:
  - `DbContextInjectionTests` fails on a public constructor in any production assembly that
    takes `AppDbContext`.
  - Every production container is built with `CompositionRoot.ServiceProviderOptions`
    (`ValidateScopes` + `ValidateOnBuild`), so a type asking for `AppDbContext` fails at startup.
  - `CompositionRootValidationTests` builds the real container that way in every test run.
- Standalone repositories open and dispose a context **per method**:

  ```csharp
  public async Task<Mailbox?> GetByIdAsync(Guid id, CancellationToken ct = default)
  {
      await using var db = await _dbFactory.CreateDbContextAsync(ct);
      return await db.Mailboxes.FindAsync([id], ct);
  }
  ```

- **No `ChangeTracker.Clear()` guards.** Every call starts with an empty tracker by construction.
- An entity a repository returns is **detached**. To save a change, the handler passes it back
  to `UpdateAsync`, which attaches it to a fresh context. Never rely on a context remembering
  an earlier load.
- A `DbContext` is **not thread-safe**. Never run two queries at once on one context (e.g.
  `Task.WhenAll` over two calls that share it). Standalone calls each have their own context and
  may overlap; calls on one unit of work may not (see §3).
- Only bootstrap code creates contexts without the factory: `AppDbContextDesignTimeFactory`
  (for `dotnet ef`) and tests.

## 3. Atomic multi-write operations: the unit of work

Writes that must commit together (e.g. a report and its filings) go through
`IUnitOfWorkFactory.Create()`:

```csharp
await using var uow = _unitOfWorkFactory.Create();
await uow.Reports.UpdateProcessingStateAsync(report, ct);
await uow.Filings.AddAsync(filing, ct);
await uow.SaveChangesAsync(ct);          // one transaction; nothing is written before this
```

- `EfUnitOfWork` owns one context (made by the factory) and creates its repositories with
  `ReportRepository.ForUnitOfWork(db)` / `FilingRepository.ForUnitOfWork(db)`. Those named
  factories are `internal`; the staging constructor is private.
- Repositories that can take part derive from `UnitOfWorkAwareRepository` and get their context
  with `await using var lease = await OpenAsync(ct);`. Standalone, the lease owns a fresh
  context and disposes it. Staging, it lends the shared one and leaves it open.
- Write through `CommitIfStandaloneAsync(db, ct)`, never `db.SaveChangesAsync` directly, so a
  staged write is not committed early.
- Use `StageUpdate` / `StagePropertyUpdate`, not raw `Update`/`Attach`, so an update does not
  clobber an insert or delete staged earlier in the same unit of work.
- Calls on one unit of work share one context: **await each before starting the next.**

## 4. Reads

- Entity reads that will not be saved back: `AsNoTracking()`.
- A read whose result the caller may pass to `UpdateAsync`/`DeleteAsync` (e.g. `GetByIdAsync`
  via `FindAsync`) may track; in standalone mode the context is disposed on return anyway, and
  in staging mode `FindAsync` must see what this unit of work already staged.
- Select only what the caller needs. `Report.AttachmentContent` is a BLOB: a query that does
  not need it must project it away (`GetAttachmentAsync`, `StageDeletesAsync` read only keys)
  (#191).
- Filter, sort and page **in SQL**. Exception: see SQLite decimals in §6.
- Paging: offset `Skip`/`Take` with a stable order (add a unique tiebreaker such as `Id` when
  the sort column is not unique). Tables are small (hundreds of rows) and the grids have page
  numbers; do not introduce keyset pagination.
- No lazy loading, no navigation properties. Relationships are configured as foreign keys
  only (`HasOne<Report>().WithMany().HasForeignKey(...)`), so there is nothing to `Include` and
  no split-query decision to make. Join explicitly in the query if you need related data.

## 5. Writes

- Insert: `Add` + commit. Full update: `UpdateAsync(entity)` (marks every column modified).
- **Partial update** of a few columns: `StagePropertyUpdate` with the property names, as in
  `ReportRepository.UpdateProcessingStateAsync`. A status change must never rewrite the
  attachment BLOB.
- **`ExecuteUpdateAsync` / `ExecuteDeleteAsync` run immediately and bypass the change tracker,
  the unit of work and `SaveChanges`.** Allowed only in standalone methods that are never part
  of a unit of work and own their whole operation (`HolidayRepository.SaveHolidaysAsync` inside
  its own transaction, `TaxpayerProfileRepository.DeleteAsync`).
  - Forbidden in `UnitOfWorkAwareRepository` subclasses: it would escape the unit of work.
  - Filing deletes by report **must** load-then-remove (see `IFilingRepository`).
  - Report deletes stage key-only stubs so the BLOB is never read (`StageDeletesAsync`).
- Cascades are defined in the database (`OnDelete(DeleteBehavior.Cascade / SetNull)`); do not
  reimplement them in C#.
- Upserts decide insert vs update **from the database inside the same context**
  (`AnyAsync` / `FindAsync`), never from a copy cached elsewhere.

## 6. SQLite specifics

- **Money is `decimal`** (CLAUDE.md rule 1) and SQLite has no decimal type: EF stores it as
  `TEXT`. Configure every money/rate column with `HasPrecision` (money `18, 2`, exchange
  rates `18, 6`) so intent is documented and the model stays portable.
- Decimal **comparison and ordering** translate (the Filings grid sorts by `TaxPayableRsd`).
  Decimal **aggregates do not** (`Sum`, `Average`, `Min`, `Max`): select the values and
  aggregate in C#, as `FilingRepository.GetFilingStatsAsync` does. This is deliberate; do not
  "fix" it into a server-side `Sum`, and never cast to `double` to make it translate.
- Prove any new decimal query against **real SQLite** in an integration test; the InMemory
  provider would accept queries SQLite cannot translate.
- Dates are `DateOnly` (CLAUDE.md rule 2), stored as `TEXT` `yyyy-MM-dd`; they compare and
  sort correctly in SQL. Convert external `DateTime` at the Infrastructure boundary.
- Enums: store as `int` with an explicit `HasConversion<int>()` where the column type matters,
  and never renumber an existing enum member (stored rows would change meaning).
- One user, one process: no multi-tenancy, no query filters, no optimistic-concurrency tokens
  today. If background work (#190) starts writing concurrently, revisit WAL mode and busy
  timeouts before adding parallel writes.

## 7. Model configuration

- One `IEntityTypeConfiguration<T>` per entity in `Persistence/Configurations/`, picked up by
  `ApplyConfigurationsFromAssembly`. Keep `AppDbContext` thin: `DbSet` properties and nothing else.
- Keys are set by Domain code, not the database: mostly `Guid` ids created in the entity
  (`Filing` and `Report` also state `ValueGeneratedNever()`), plus natural keys where the data
  has one (`ExchangeRate` is keyed by date + currency, `UserPreference` by its key string).
  Never add a database-generated key.
- Give every string column a `HasMaxLength` and every optional column an explicit
  `IsRequired(false)`.
- Domain entities have private setters and private/parameterless constructors for EF; keep
  invariants in Domain, not in configuration.
- Value objects: map as plain columns or a value converter. If one ever needs several columns,
  prefer an EF Core 10 complex type (`ComplexProperty`) over an owned type.
- **Never call `EnableSensitiveDataLogging`** (an architecture test enforces it); log metadata
  only (see `.claude/rules/infrastructure-layer.md`).

## 8. Migrations

- **Applied automatically at startup** by `DatabaseInitializer` (with a timeout that turns a
  stuck migration lock into a clear error). There is no DBA and no SQL-script deployment; each
  user's database is migrated on their machine. Do not replace this with idempotent scripts.
- **Forward-only and never destructive**: never edit or delete a shipped migration, never drop
  or rename a column holding user data without a copy step in the same migration.
- Name: `NNNN_PascalCaseDescription`, the next number after the newest migration, e.g.
  `0018_FilingSomething`. Run from the repo root:

  ```bash
  dotnet ef migrations add 0018_Description --project src/Rentier.Infrastructure --startup-project src/Rentier.Infrastructure
  ```

- Review the generated `Up`/`Down` and the snapshot diff: SQLite cannot alter most column
  properties in place, so EF rebuilds the table. Check that data is copied.
- Migration tests run in CI (`Migration Tests` job). Add or extend one for any migration that
  moves or transforms data.

## 9. Packages

- EF Core packages are pinned in `Directory.Packages.props` (central package management) to
  the **same exact 10.0.x version**: `Microsoft.EntityFrameworkCore.Sqlite`, `.Design`,
  `.InMemory` and `.Tools`. EF Core 11 needs .NET 11; Rentier targets `net10.0`, so an
  unpinned `dotnet add package` resolving 11.x fails or mismatches.
- Upgrades go through the `package-upgrade` skill; a major EF version is its own PR.

## 10. Testing

Use `rentier-integration-tests` for the playbook. EF-specific points:

- Repository tests use **SQLite in-memory** on a kept-open connection through
  `TestDbContextFactory`, so every per-call context sees the same database. Prefer it over the
  InMemory provider: it runs real SQL translation, constraints and cascades.
- Test the #119 shape for any new read/write method: change or delete the row through another
  context, then read or write through the repository, and assert it sees the current row.
- Do not mock `DbContext`/`DbSet`. Application handler tests mock the repository interfaces
  with NSubstitute instead.

## Review checklist

- [ ] No `AppDbContext` constructor parameter outside `EfUnitOfWork`; no `ChangeTracker.Clear()`.
- [ ] Every standalone method opens its own context with `await using`.
- [ ] Unit-of-work repositories use `OpenAsync` + `CommitIfStandaloneAsync`, and contain no
      `ExecuteUpdate`/`ExecuteDelete`.
- [ ] Read-only entity queries use `AsNoTracking`; BLOBs are not loaded unless needed.
- [ ] No decimal aggregate in SQL, no `double` in money paths.
- [ ] New migration is additive, numbered, reviewed, and covered by a migration test if it moves data.
- [ ] All EF Core packages on one exact 10.0.x version.
