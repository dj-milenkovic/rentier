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
- The factory uses `AddDbContextFactory`, not `AddPooledDbContextFactory`: a desktop app opens a handful of
  contexts per user action, so pooling's saving is negligible next to SQLite I/O, and plain
  contexts need no reset.
- Contexts do not share a connection, so concurrent writes contend for SQLite's file lock.
  `DatabaseInitializer` switches the file to WAL so readers are not blocked, and a write that
  meets another write is retried until the command timeout (Microsoft.Data.Sqlite's 30 s
  default, the "Default Timeout" keyword), which is ample for this app's millisecond writes.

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
- Deleting a report that the unit of work already tracks goes through its tracked entry
  (`ReportRepository`), so an insert staged earlier is cancelled rather than sent and then
  deleted.

**SQLite specifics**
- SQLite cannot `SUM` decimal columns server-side; aggregates fetch only the needed values
  and sum in memory.
- EF Core's SQLite provider registers the `EF_DECIMAL` collation (used by every `ORDER BY` on a
  decimal column) with a culture-sensitive `decimal.Parse`: under a decimal-comma culture it
  silently misorders, and where `.` does not parse (fr-FR, ar-SA, fa-IR) it throws inside a
  native callback, which hangs the test host. `AppDbContext`'s constructor re-registers it
  through `InvariantDecimalCollation` after EF's own registration, on owned and caller-supplied
  connections alike. The replacement never throws, and unparsable text sorts last. An interceptor
  would not cover caller-supplied open connections, and replacing `SqliteRelationalConnection`
  uses EF-internal API. Switching to `AddPooledDbContextFactory` would skip the constructor on
  reuse and must keep this registration. `SqliteDatabaseCreator`'s read-only existence-check
  connection keeps EF's comparer, which is harmless because it never sorts.
- Duplicate detection folds case the same way in SQL and in memory: SQLite's `NOCASE` and
  `upper()` fold ASCII only, so the in-memory side uses an ASCII-only upper-casing, not
  `ToUpper()` or `OrdinalIgnoreCase`.
- A filing without a recorded income currency (created before migration 0017) matches any
  currency; treating it as a different event would re-file every re-imported legacy event.
- Text search uses `LIKE` so matching is case-insensitive, like the Filings page.
- Date column filters (`FilingRepository.ApplyColumnFilters`, `ReportRepository.GetPagedAsync`) match
  `LIKE` against the column's parameterless `ToString()`, which the SQLite provider translates to
  the stored `yyyy-MM-dd` text, so no .NET culture is involved. The provider does not translate
  `ToString(IFormatProvider)`, so CA1305 is suppressed around exactly these statements with
  `#pragma warning disable/restore CA1305` (#263). The th-TH filter tests pin it.
- Report filters run in SQL (correlated counts) so `TotalCount` and paging reflect the
  filter. An importer filter that matched no importer narrows to nothing; it must not fall
  through to "all reports".
- Queries in one handler run sequentially: a `DbContext` is not thread-safe.
- Report queries that do not need the attachment never select its BLOB column (#191):
  `ReportRepository.GetPagedAsync` projects to `ReportListItem` before paging, and deleting by
  id reads only the keys that exist and removes key-only stand-ins (EF's
  `DELETE … WHERE Id = @id` needs no other column).
- `DatabaseInitializer` removes a stale `__EFMigrationsLock` row (left by an interrupted
  migration) only while holding `MigrationFileLock`, and first checks that the table exists:
  EF Core's SQLite provider (`SqliteHistoryRepository`) creates it only once a migration ran
  with a lock-taking EF Core version. The file lock is what tells a stale row from a live
  one: while another process holds it, its row is never removed, or two processes could
  migrate at once.
- A shipped migration's id is never renamed: a database that already applied it would apply
  it again under the new id. `MigrationChainTests` counts the history, and 0019 exists twice
  (two migrations added in parallel).
- `MigrationFileLock.AcquireAsync` retries on an `IOException` (other than
  `DirectoryNotFoundException` or `PathTooLongException`), which means the lock file is held
  by another process. Other failures, such as no access to the folder, surface as
  `UnauthorizedAccessException` or `DirectoryNotFoundException` and are not retried.

**Paging**
- Paging arithmetic cannot overflow `int`: `PageMath.TotalPages` computes
  `(total - 1) / size + 1`, not `(total + size - 1) / size`, and `PaginationValidator`
  rejects a page whose row offset `(page - 1) * size` does not fit in an `int`
  (`PageMath.IsOffsetInRange`), so `PageMath.Skip` never overflows.

**Mapping**
- `MailboxCursor` is an abstract discriminated union. EF Core cannot own abstract types, so
  its values (last sync date, last UID, UIDVALIDITY) are stored as columns on `Mailboxes` via private backing fields; `Cursor` is
  ignored by EF and computed from them.
- `PublicHoliday.Source` (`HolidaySource`) is stored as an `int`, so its values are never
  renumbered; migration 0019 gave every existing row 0 (`Manual`). What `Manual` means for an
  import: [Filing deadline](../../.claude/skills/rentier-tax-rules/SKILL.md#filing-deadline).
- `Report.OriginalReportId` is getter-only; EF reads it through the auto-property backing
  field.
- `Filing`'s internal constructor (EF hydration and test seeding) does not enforce
  `CreateFromIncome` invariants: EF hydrates data that was validated on creation.
  `InternalsVisibleTo` exposes it to the unit-test project.
- Rollback failure in `HolidayRepository` is logged, not rethrown: the original exception is
  the root cause.

**Payment notes write (`FilingRepository.TryUpdatePaymentNotesAsync`)**
- `UpdateAsync` writes every column, so a notes edit made from a stale entity could revert a
  status change. This write re-reads status and notes inside a transaction, returns false when
  they differ from the values the edit was checked against, and updates only `PaymentNotes`.
  The SQLite provider starts the transaction with `BEGIN IMMEDIATE`, so no other writer can
  change the row between the comparison and the write. It refuses to run in a unit of work,
  because its own transaction would escape it.

## Consequences

Integration tests for repositories include "Long-lived repository" sections (for example in
`FilingRepositoryTests` and `MailboxRepositoryTests`) and `LongLivedHandlersScenario`.
