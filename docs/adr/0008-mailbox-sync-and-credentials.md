# 0008. Mailbox sync and credential stores

- Status: Accepted
- Date: 2026-12-17

## Context

Statements arrive by email. A skipped message is lost income; a stored password is a
liability. Passwords never go into SQLite (CLAUDE.md rule 3).

## Decision

**Sync (`ImapMailboxSyncService`)**
- Each importer keeps its own UID cursor (`Importer.LastSyncedUid`), so an importer added
  later still finds statements that arrived before it. A UID cursor is only set by a run that
  searched everything the importer still needed; a date replay leaves it as it was.
- UIDs are only meaningful for one folder `UIDVALIDITY` (#241). The mailbox cursor
  records it (`Cursor_UidValidity`, migration `0019_ImapUidValidityAndImporterCursor`); when
  the server reports a different value, every stored UID cursor is discarded and the importer
  is caught up by date. A cursor saved before `UIDVALIDITY` was tracked is "unbound": it still
  holds back the failures below it, but only a date catch-up beside it binds a new cursor. The
  importer cursor is saved before the mailbox `UIDVALIDITY`, so a run that stops in between
  re-scans by date (safe) and never trusts an old cursor under a new `UIDVALIDITY`.
- The cursor never moves past a message that failed: an incremental sync only searches UIDs
  above the cursor, so a skipped message (and its income) would be lost for good. The
  cursor stops just below the lowest failed UID; succeeding UIDs above it are re-scanned and
  skipped as already imported.
- Sender checks (`SenderPolicy`, #215, #253): a message is imported only when its single From
  address matches the importer's From filter **and** the receiving server confirmed that
  domain with DKIM or DMARC (the topmost `Authentication-Results` header; SPF alone is not
  enough). A message that is not from that sender, or is over `MAX_MESSAGE_BYTES`, is skipped
  with a warning and the cursor passes it. A message the server did not verify (no usable
  header) is a setup problem, so it is held back like a failed one and retried. An importer
  without a valid From filter imports nothing.
- Isolation: one bad message is recorded and the rest continue; one importer's failure
  (invalid regex, failed search) is recorded and the other importers continue.
- Search (`BuildBaseQuery`): a full replay with no date fetches everything; an incremental run
  searches the UIDs above the trusted cursor, and an importer without one is caught up by
  date; a replay from a date searches by date.
- The attachment regex (`AttachmentPattern`, the single definition used for validation
  and matching) is built once per importer with a match timeout, so a catastrophically
  backtracking user pattern becomes a per-message error instead of a hang. An empty
  pattern means "no attachment filter" for validation and "skip all attachments" when
  matching. (Whether those two readings should agree is not decided here.)
- Nothing about message content (subject, attachment name) is put in exception or log
  messages.

**Credentials**
- `UpdateMailboxCommandHandler` saves the credential before the DB row, so a credential
  failure never leaves new connection details with no matching password.
- Keys follow `Rentier/<entity-type>/<entity-id>/<field>` (`CredentialKeys`).
- `LazyCredentialStore` is the registered `ICredentialStore`. It picks the platform store on
  the first credential call, not at startup (#192): on Linux the choice is a D-Bus round trip
  to the Secret Service that can be slow or hang, and only mailbox features need it. The
  choice is made once per session (a keyring daemon that starts later is picked up after a
  restart), and a store that does not answer within `SelectionTimeout` becomes a
  `NullCredentialStore` whose calls fail with `Error.ProviderUnavailable`.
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

`ImapCursorAdvanceTests` and `ImapMailboxSyncServiceTests` pin the cursor rules;
`SenderPolicyTests` pin the sender checks.
