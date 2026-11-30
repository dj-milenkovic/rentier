# 0005. Persistence

- Status: Accepted
- Date: 2026-11-30

## Context

Rentier is a desktop app on SQLite with EF Core. There is no request scope, ViewModels keep
handlers for as long as a page is open, and some operations must commit several writes
atomically.

## Decision

**DbContext lifetime**
- Repositories and `AppDbContext` are registered **transient**
  (`InfrastructureServiceExtensions`): each service gets its own context, so a repository
  resolved from DI commits each write on its own. Operations that must commit several
  writes atomically go through `IUnitOfWorkFactory`.
- `EfUnitOfWorkFactory` creates contexts itself rather than resolving them from the root
  container, which would otherwise keep every transient context alive until shutdown.
- A context outlives one operation (pages keep their handlers), so repositories never
  serve a copy cached by an earlier call (#119): reads use fresh queries, updates detach
  any earlier copy before attaching the incoming one, upserts decide insert-vs-update
  from the database, and `SetValues` is applied to the database's current row.
  `ReportImportDialogService` resolves the import handler per call, in its own scope, so
  each import gets a short-lived context.

**Units of work**
- `UnitOfWorkAwareRepository` has two modes: standalone (every write commits immediately)
  and staging (writes are staged, `SaveChangesAsync` on the unit of work commits them).
  It is `private protected`: only Infrastructure repositories derive from it, and only
  `EfUnitOfWork` can create a staging instance.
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
  its values are stored as columns on `Mailboxes` via private backing fields; `Cursor` is
  ignored by EF and computed from them.
- `Report.OriginalReportId` is getter-only; EF reads it through the auto-property backing
  field.
- `Filing`'s internal constructor (EF hydration and test seeding) does not enforce
  `CreateFromIncome` invariants: EF hydrates data that was validated on creation.
  `InternalsVisibleTo` exposes it to the unit-test project.
- Rollback failure in `HolidayRepository` is logged, not rethrown: the original exception is
  the root cause.

## Consequences

Integration tests for repositories include "long-lived repository" cases
(`LongLivedHandlersScenario`, the `*_DoesNotServeCachedCopy` tests).
