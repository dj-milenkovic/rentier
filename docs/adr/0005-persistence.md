# 0005. Persistence

- Status: Accepted
- Date: 2026-12-17

## Context

Rentier is a desktop app on SQLite with EF Core. There is no request scope, ViewModels keep
handlers for as long as a page is open, and some operations must commit several writes
atomically.

## Decision

**DbContext lifetime**
- `AppDbContext` is never injected. `InfrastructureServiceExtensions` registers
  `IDbContextFactory<AppDbContext>` (not pooled) and removes the context's own scoped
  registration, so asking the container for `AppDbContext` fails at container build. The
  desktop root container is never disposed and would keep an injected context for the whole
  session (#222); `DbContextInjectionTests` enforces this.
- Repositories open one short-lived context per call and dispose it before returning, so
  each write commits on its own and each read reflects the database as it is now. Nothing
  is cached between calls: an entity loaded by one call can never be written back stale by
  a later one (#119). Upserts decide insert-vs-update from the database and apply
  `SetValues` to the database's current row; inside a unit of work (shared context), an
  update detaches any earlier tracked copy before attaching the incoming one. Handlers (and `ReportImportDialogService`) can therefore be held
  for as long as a page is open.
- Contexts do not share a connection, so concurrent writes contend for SQLite's file lock.
  `DatabaseInitializer` switches the file to WAL so readers are not blocked, and a write that
  meets another write is retried until the command timeout.

**Units of work**
- Operations that must commit several writes atomically go through `IUnitOfWorkFactory`.
  `EfUnitOfWorkFactory` creates one context per unit of work from the factory and the unit
  of work owns it (disposing it disposes the context); it is never resolved from DI.
- `UnitOfWorkAwareRepository` has two modes: standalone (a context per call, every write
  commits immediately) and staging (the unit of work's shared context; writes are staged and
  `SaveChangesAsync` on the unit of work commits them). The shared-context constructor and
  the derived types' `ForUnitOfWork` factories keep staging instances creatable only by
  `EfUnitOfWork`; the base class is `private protected`, so only Infrastructure repositories
  derive from it.
- Inside a unit of work, staged changes count: a tracked filing's staged values win over
  its database row, staged inserts and updates match on their new values, staged deletes
  drop out. Entry states are set explicitly, so change detection is skipped.

**SQLite specifics**
- SQLite cannot `SUM` decimal columns server-side; aggregates fetch only the needed values
  and sum in memory.
- Duplicate detection folds case the same way in SQL and in memory: SQLite's `NOCASE` and
  `upper()` fold ASCII only, so the in-memory side uses an ASCII-only upper-casing, not
  `ToUpper()` or `OrdinalIgnoreCase`.
- A filing without a recorded income currency (created before migration 0017) matches any
  currency; treating it as a different event would re-file every re-imported legacy event.
- Text search uses `LIKE` so matching is case-insensitive, like the Filings page.
- Report filters run in SQL (correlated counts) so `TotalCount` and paging reflect the
  filter. An importer filter that matched no importer narrows to nothing; it must not fall
  through to "all reports".
- Queries in one handler run sequentially: a `DbContext` is not thread-safe.

**Mapping**
- `MailboxCursor` is an abstract discriminated union. EF Core cannot own abstract types, so
  its values (last sync date, last UID, UIDVALIDITY) are stored as columns on `Mailboxes` via private backing fields; `Cursor` is
  ignored by EF and computed from them.
- `Report.OriginalReportId` is getter-only; EF reads it through the auto-property backing
  field.
- `Filing`'s internal constructor (EF hydration and test seeding) does not enforce
  `CreateFromIncome` invariants: EF hydrates data that was validated on creation.
  `InternalsVisibleTo` exposes it to the unit-test project.
- Rollback failure in `HolidayRepository` is logged, not rethrown: the original exception is
  the root cause.

## Consequences

Integration tests for repositories include "Long-lived repository" sections (for example in
`FilingRepositoryTests` and `MailboxRepositoryTests`) and `LongLivedHandlersScenario`.
