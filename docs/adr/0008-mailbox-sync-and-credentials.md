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
  re-scans by date (safe) and never trusts an old cursor under a new `UIDVALIDITY`. The
  mailbox cursor date is the floor of a date-based catch-up, so it is not advanced while an
  importer that needs a catch-up has not had it.
- Cursor writes never undo a concurrent edit, and an edit never writes back a stale cursor.
  `ImporterRepository.UpdateAsync` is one `UPDATE` that clears `LastSyncedUid` when the search
  settings changed, comparing against the stored row, not the loaded `Importer`: that copy may
  predate a sync's cursor move or a `UIDVALIDITY` change, and writing its value back would make
  the next sync trust a stale UID. `ImporterRepository.UpdateSyncedUidAsync` writes the cursor
  only if the importer and its mailbox connection still match what was searched.
  `MailboxRepository.UpdateAsync` clears the importers' cursors, then the mailbox's, both
  compared against the stored connection and in one transaction; the importers go first
  because the second statement changes the connection they are compared to.
- The cursor never moves past a message that failed: an incremental sync only searches UIDs
  above the cursor, so a skipped message (and its income) would be lost for good. The
  cursor stops just below the lowest failed UID; succeeding UIDs above it are re-scanned and
  skipped as already imported.
- Same content under another name (#336): a statement downloaded from Rentier and imported as a
  file has another report name than its mail copy. Sync therefore also skips an attachment, after
  both name checks, when `ReportRepository.HasFiledCopyAsync` finds a report of the same importer
  that (1) has exactly the same, non-empty bytes, (2) is `Processed` and (3) still has a filing
  linked to it. In every other case the statement is added. The linked filing is required: a copy
  imported while the mail report still existed is `Processed` with no filing of its own, and after
  the mail report and its filing are deleted, skipping on content alone would lose that income.
  A skipped attachment counts as handled, so the cursor passes it. There is no hash column: the
  query runs only for a new name, is limited to one importer and compares length before bytes, so
  a migration and a backfill are not justified unless this is measured to be slow.
  Limits: only byte-identical files match (a statement exported again or saved by another program
  is listed again). When the copy has several filings and only some were deleted, a replay does
  not restore the missing ones; import the file under another name, or delete the report and
  import it again.
- Sender checks (`SenderPolicy`, #215, #253): a message is imported only when its single From
  address matches the importer's From filter **and** the receiving server confirmed that
  domain with DKIM or DMARC (the topmost `Authentication-Results` header; SPF alone is not
  enough). A message that is not from that sender, or is over `MAX_MESSAGE_BYTES`, is skipped
  with a warning and the cursor passes it. A message the server did not verify (no usable
  header) is a setup problem, so it is held back like a failed one and retried. An importer
  without a valid From filter imports nothing. A mailbox-linked importer therefore cannot be
  saved without one: `Importer.UpdateDetails` throws a `DomainException` when a mailbox is
  linked and the From filter is not a sender domain or address (`SenderFilter.FromText`),
  because free text would match no sender. The From count is taken on the raw headers,
  because MimeKit merges several From headers into one list. A DMARC result that decided
  (pass or fail) is the server's own verdict on the From domain and overrules DKIM, which also
  covers a server reading the From differently than MimeKit; without one (none, temperror,
  permerror) an aligned DKIM signature decides.
- Isolation: one bad message is recorded and the rest continue; one importer's failure
  (missing From filter or attachment regex, invalid regex, failed search) is recorded and the other importers continue.
- Search (`BuildBaseQuery`): a full replay with no date fetches everything; an incremental run
  searches the UIDs above the trusted cursor, and an importer without one is caught up by
  date; a replay from a date searches by date.
- The attachment regex (`AttachmentPattern`, the single definition used for validation
  and matching) is built once per importer with a match timeout, so a catastrophically
  backtracking user pattern becomes a per-message error instead of a hang.
- An importer linked to a mailbox must have an attachment regex (#288). A blank one (empty or
  whitespace only, `Importer.HasAttachmentRegex`) would import nothing, so
  `Importer.UpdateDetails` rejects it like a missing From filter. Sync treats an importer stored
  with one before this rule as failed as a whole: no search, its cursor and the mailbox date are
  kept, and the sync log says how to fix it. Without a mailbox (manual import only) it may stay
  blank. `AttachmentPattern.Validate` checks syntax only. Setting the regex clears the
  importer's UID cursor like any filter change, so the next sync catches up by date and finds
  the statements earlier runs passed over again, back to `DEFAULT_LOOKBACK_DAYS` or the mailbox
  cursor date, whichever is earlier. The mailbox date is held while an importer fails as a whole
  so that this window does not shrink past mail the importer never searched; older mail needs a
  replay from date.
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
  `NullCredentialStore` whose calls fail with `Error.ProviderUnavailable`. The connect runs
  under `Task.Run`, because it may do blocking work before its first await and the first
  caller can be on the UI thread; a connect that misses `SelectionTimeout` is left to finish
  or fail on its own, and its result is ignored.
- macOS: the `security` CLI is called with `ArgumentList` (no shell, no injection). A save
  runs `security -i` and writes one `add-generic-password ... -U -X <hex>` line to stdin, so
  the secret is never in argv (`ps`); `add-generic-password -w` with the value on stdin
  stores an empty password (#324). The key must not contain a quote, backslash or control
  character, and the line must fit `MacOsSecurityProtocol.MaxCommandLineBytes`, a
  conservative margin under the interactive line buffer. `-i` exit codes are not trusted: the
  save reads the item back and fails with `CredentialWriteFailed` on a mismatch, and `-i`
  output is never put into an error because it may echo the command line. A read uses
  `find-generic-password -g` and parses the `password:` line on stderr (quoted text, or
  `0x` hex decoded as UTF-8), without trimming. stdout and stderr are read concurrently to
  avoid a full-buffer deadlock and are never logged. Exit code 44 means "item not found". An
  empty stored password is reported the same way, because only the old save could write one.
- Linux: any D-Bus failure (unset `DBUS_SESSION_BUS_ADDRESS` in headless CI, a rejected
  connection, an internal timeout) means "no Secret Service"; fall back to
  `NullCredentialStore`.
- Windows: `CredentialManager` targets XP+; .NET 10 only runs on far newer Windows, so the
  unversioned `windows` platform floor is always satisfied.
- Deletes are idempotent on every platform.

## Consequences

`ImapCursorAdvanceTests` and `ImapMailboxSyncServiceTests` pin the cursor rules;
`SenderPolicyTests` pin the sender checks.
