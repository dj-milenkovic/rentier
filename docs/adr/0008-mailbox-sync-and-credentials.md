# 0008. Mailbox sync and credential stores

- Status: Accepted
- Date: 2026-11-30

## Context

Statements arrive by email. A skipped message is lost income; a stored password is a
liability. Passwords never go into SQLite (CLAUDE.md rule 3).

## Decision

**Sync (`ImapMailboxSyncService`)**
- The cursor never moves past a message that failed: an incremental sync only searches
  UIDs above the cursor, so a skipped message (and its income) would be lost for good. The
  cursor stops just below the lowest failed UID (UIDs are per folder, shared by all
  importers); succeeding UIDs above it are re-scanned and skipped as already imported.
- Isolation: one bad message is recorded and the rest continue; one importer's failure
  (invalid regex, failed search) is recorded and the other importers continue.
- Search: full replay with no date fetches everything; incremental prefers the UID filter,
  else the date filter.
- The attachment regex (`AttachmentPattern`, the single definition used for validation
  and matching) is built once per importer with a match timeout, so a catastrophically
  backtracking user pattern becomes a per-message error instead of a hang. An empty
  pattern means "skip all attachments".
- Nothing about message content (subject, attachment name) is put in exception or log
  messages.

**Credentials**
- `UpdateMailboxCommandHandler` saves the credential before the DB row, so a credential
  failure never leaves new connection details with no matching password.
- Keys follow `Rentier/<entity-type>/<entity-id>/<field>` (`CredentialKeys`).
- macOS: the `security` CLI is called with `ArgumentList` (no shell, no injection) and the
  password is written to stdin, never passed as `-w <value>`, so it never appears in
  `ps`. stdout and stderr are read concurrently to avoid a full-buffer deadlock. Exit code
  44 means "item not found".
- Linux: any D-Bus failure (unset `DBUS_SESSION_BUS_ADDRESS` in headless CI, a rejected
  connection, an internal timeout) means "no Secret Service"; fall back to
  `NullCredentialStore`.
- Windows: `CredentialManager` targets XP+; .NET 10 only runs on far newer Windows, so the
  unversioned `windows` platform floor is always satisfied.
- Deletes are idempotent on every platform.

## Consequences

`ImapCursorAdvanceTests` and `ImapMailboxSyncServiceTests` pin the cursor rules.
