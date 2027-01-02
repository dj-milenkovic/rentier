using Microsoft.Extensions.Logging;

namespace Rentier.Infrastructure.Logging;

/// <summary>
/// Source-generated log messages for Infrastructure adapters. Generated methods check
/// <see cref="ILogger.IsEnabled"/> before doing any work, so disabled levels (Debug, most of the
/// time) cost nothing. Keeping every template here also makes the content rule easy to review:
/// ids, codes, counts and dates only — never amounts, tickers, names, subjects or raw text.
/// </summary>
internal static partial class InfrastructureLog
{
    // ── NBS exchange rates (1xxx) ────────────────────────────────────────────

    [LoggerMessage(1001, LogLevel.Debug, "NBS rate cache hit: {Currency} on {Date}")]
    public static partial void NbsCacheHit(this ILogger logger, string currency, DateOnly date);

    [LoggerMessage(1002, LogLevel.Debug, "NBS rate cache miss: {Currency} on {Date}; fetching from the NBS web app")]
    public static partial void NbsCacheMiss(this ILogger logger, string currency, DateOnly date);

    [LoggerMessage(1003, LogLevel.Warning, "NBS web app returned HTTP {StatusCode} for {Date}")]
    public static partial void NbsHttpError(this ILogger logger, int statusCode, DateOnly date);

    [LoggerMessage(1004, LogLevel.Warning, "NBS web app request failed for {Date}")]
    public static partial void NbsRequestFailed(this ILogger logger, Exception exception, DateOnly date);

    [LoggerMessage(1005, LogLevel.Debug, "Parsed {Count} NBS rates for {Date}")]
    public static partial void NbsRatesParsed(this ILogger logger, int count, DateOnly date);

    [LoggerMessage(1006, LogLevel.Warning, "Could not cache {Count} NBS rates for {Date}")]
    public static partial void NbsCacheWriteFailed(this ILogger logger, Exception exception, int count, DateOnly date);

    [LoggerMessage(1007, LogLevel.Warning, "Failed to parse the NBS web app page for {Date}")]
    public static partial void NbsParseFailed(this ILogger logger, Exception exception, DateOnly date);

    [LoggerMessage(1009, LogLevel.Warning, "NBS web app page for {Date} is not a readable rate list ({Problem})")]
    public static partial void NbsPageUnreadable(this ILogger logger, DateOnly date, string problem);

    [LoggerMessage(1010, LogLevel.Debug, "NBS web app refused {Date}")]
    public static partial void NbsRefusedDate(this ILogger logger, DateOnly date);

    [LoggerMessage(1011, LogLevel.Debug, "NBS formed no list on {Date}; the list in force was formed on {FormationDate}")]
    public static partial void NbsNoListFormed(this ILogger logger, DateOnly date, DateOnly formationDate);

    [LoggerMessage(1012, LogLevel.Warning, "NBS web app list for {Date} has no single readable {Currency} rate")]
    public static partial void NbsRequestedRateUnreadable(this ILogger logger, DateOnly date, string currency);

    // ── IBKR statement parsing (2xxx) ────────────────────────────────────────

    [LoggerMessage(2001, LogLevel.Warning, "Could not read the statement as CSV")]
    public static partial void StatementUnreadable(this ILogger logger, Exception exception);

    [LoggerMessage(2002, LogLevel.Warning, "Statement has no recognised IBKR sections ({RowCount} rows)")]
    public static partial void StatementHasNoSections(this ILogger logger, int rowCount);

    [LoggerMessage(2003, LogLevel.Debug, "Parsed statement: {Dividends} dividends, {Interest} interest, {FxRates} FX rates, {Diagnostics} diagnostics, {Accounts} accounts")]
    public static partial void StatementParsed(this ILogger logger, int dividends, int interest, int fxRates, int diagnostics, int accounts);

    [LoggerMessage(2004, LogLevel.Warning, "Unexpected failure while parsing the statement")]
    public static partial void StatementParseFailed(this ILogger logger, Exception exception);

    // ── Holiday import (3xxx) ────────────────────────────────────────────────

    [LoggerMessage(3001, LogLevel.Warning, "Holiday import request failed for {Year}")]
    public static partial void HolidayRequestFailed(this ILogger logger, Exception exception, int year);

    [LoggerMessage(3002, LogLevel.Warning, "Holiday page for {Year} has no #holidays-table; the site layout may have changed")]
    public static partial void HolidayTableMissing(this ILogger logger, int year);

    [LoggerMessage(3003, LogLevel.Warning, "No national holidays found for {Year}")]
    public static partial void NoHolidaysFound(this ILogger logger, int year);

    [LoggerMessage(3004, LogLevel.Debug, "Imported {Count} national holidays for {Year}")]
    public static partial void HolidaysImported(this ILogger logger, int count, int year);

    [LoggerMessage(3005, LogLevel.Warning, "Failed to parse the holiday page for {Year}")]
    public static partial void HolidayParseFailed(this ILogger logger, Exception exception, int year);

    [LoggerMessage(3006, LogLevel.Warning, "Holiday page for {Year}: row {RowNumber} could not be read; the whole year was rejected")]
    public static partial void HolidayRowUnreadable(this ILogger logger, int year, int rowNumber);

    [LoggerMessage(3007, LogLevel.Information, "Holiday save refused: the stored holidays changed since the page loaded them")]
    public static partial void HolidaySaveStale(this ILogger logger);

    // ── Mailbox sync (4xxx) ──────────────────────────────────────────────────

    [LoggerMessage(4001, LogLevel.Information, "Syncing mailbox {MailboxId} with {ImporterCount} importers")]
    public static partial void MailboxSyncStarted(this ILogger logger, Guid mailboxId, int importerCount);

    [LoggerMessage(4002, LogLevel.Warning, "Mailbox {MailboxId}: password unavailable ({Code}); sync skipped")]
    public static partial void MailboxPasswordUnavailable(this ILogger logger, Guid mailboxId, string code);

    [LoggerMessage(4003, LogLevel.Information, "Mailbox {MailboxId} sync finished: {ReportsCreated} reports created, {ErrorCount} errors")]
    public static partial void MailboxSyncFinished(this ILogger logger, Guid mailboxId, int reportsCreated, int errorCount);

    [LoggerMessage(4004, LogLevel.Warning, "IMAP sync failed for mailbox {MailboxId}")]
    public static partial void MailboxSyncFailed(this ILogger logger, Exception exception, Guid mailboxId);

    [LoggerMessage(4005, LogLevel.Debug, "Importer {ImporterId}: {MessageCount} matching messages")]
    public static partial void ImporterMessagesMatched(this ILogger logger, Guid importerId, int messageCount);

    [LoggerMessage(4006, LogLevel.Debug, "Importer {ImporterId}: processing UID {Uid}")]
    public static partial void ImporterProcessingMessage(this ILogger logger, Guid importerId, uint uid);

    [LoggerMessage(4007, LogLevel.Warning, "Importer {ImporterId}: message UID {Uid} failed")]
    public static partial void ImporterMessageFailed(this ILogger logger, Exception exception, Guid importerId, uint uid);

    [LoggerMessage(4008, LogLevel.Warning, "Importer {ImporterId} failed")]
    public static partial void ImporterFailed(this ILogger logger, Exception exception, Guid importerId);

    [LoggerMessage(4009, LogLevel.Warning, "Mailbox {MailboxId}: UIDVALIDITY changed from {StoredUidValidity} to {CurrentUidValidity}; importers catch up by date")]
    public static partial void MailboxUidValidityChanged(this ILogger logger, Guid mailboxId, long storedUidValidity, long currentUidValidity);

    [LoggerMessage(4010, LogLevel.Information, "Importer {ImporterId}: changed or deleted during sync; its cursor was not saved")]
    public static partial void ImporterCursorNotSaved(this ILogger logger, Guid importerId);

    [LoggerMessage(4011, LogLevel.Information, "Mailbox {MailboxId}: connection changed or mailbox deleted during sync; its cursor was not saved")]
    public static partial void MailboxCursorNotSaved(this ILogger logger, Guid mailboxId);

    [LoggerMessage(4012, LogLevel.Information, "Mailbox {MailboxId}: UIDVALIDITY not recorded yet; importer UID cursors are checked by a date catch-up")]
    public static partial void MailboxUidValidityNotRecorded(this ILogger logger, Guid mailboxId);

    [LoggerMessage(4013, LogLevel.Warning, "Importer {ImporterId}: message UID {Uid} not imported, sender check {Verdict}")]
    public static partial void ImporterMessageRejected(this ILogger logger, Guid importerId, uint uid, Sync.SenderVerdict verdict);

    [LoggerMessage(4014, LogLevel.Warning, "Importer {ImporterId}: message UID {Uid} skipped, {Size} bytes is over the {Limit} byte limit")]
    public static partial void ImporterMessageTooLarge(this ILogger logger, Guid importerId, uint uid, long size, int limit);

    [LoggerMessage(4015, LogLevel.Warning, "Importer {ImporterId}: From filter is not a domain or address; importer skipped")]
    public static partial void ImporterSenderFilterInvalid(this ILogger logger, Guid importerId);

    [LoggerMessage(4016, LogLevel.Warning, "Importer {ImporterId}: attachment regex is blank; importer skipped")]
    public static partial void ImporterAttachmentRegexMissing(this ILogger logger, Guid importerId);

    // ── Startup (5xxx) ───────────────────────────────────────────────────────

    [LoggerMessage(5001, LogLevel.Information, "Credential store provider: {Provider}")]
    public static partial void CredentialStoreSelected(this ILogger logger, string provider);

    [LoggerMessage(5002, LogLevel.Warning, "Credential store unavailable ({Code}); mailbox credentials cannot be saved or read")]
    public static partial void CredentialStoreUnavailable(this ILogger logger, string code);

    [LoggerMessage(5013, LogLevel.Warning, "Credential store did not respond within {TimeoutSeconds} s; mailbox credentials cannot be saved or read until restart")]
    public static partial void CredentialStoreSelectionTimedOut(this ILogger logger, int timeoutSeconds);

    [LoggerMessage(5003, LogLevel.Warning, "Update check failed; the app will continue without update information.")]
    public static partial void UpdateCheckFailed(this ILogger logger, Exception exception);

    [LoggerMessage(5004, LogLevel.Information, "Update check skipped: this copy is not a Velopack install, so it cannot update itself.")]
    public static partial void UpdateCheckSkippedNotInstalled(this ILogger logger);

    [LoggerMessage(5005, LogLevel.Information, "Update available: version {TargetVersion}")]
    public static partial void UpdateAvailable(this ILogger logger, string targetVersion);

    [LoggerMessage(5012, LogLevel.Debug, "Update release notes read: {VersionCount} version(s) newer than the installed one")]
    public static partial void UpdateReleaseNotesRead(this ILogger logger, int versionCount);

    [LoggerMessage(5006, LogLevel.Debug, "No update available")]
    public static partial void UpdateNotAvailable(this ILogger logger);

    [LoggerMessage(5007, LogLevel.Warning, "Update download failed")]
    public static partial void UpdateDownloadFailed(this ILogger logger, Exception exception);

    [LoggerMessage(5008, LogLevel.Warning, "Applying the downloaded update failed")]
    public static partial void UpdateApplyFailed(this ILogger logger, Exception exception);

    [LoggerMessage(5009, LogLevel.Information, "Update download cancelled")]
    public static partial void UpdateDownloadCancelled(this ILogger logger);

    [LoggerMessage(5010, LogLevel.Information, "Installed apps entry updated to version {Version}")]
    public static partial void InstalledAppsEntryUpdated(this ILogger logger, string version);

    [LoggerMessage(5011, LogLevel.Warning, "Updating the installed apps entry failed; Settings > Apps keeps showing the old version")]
    public static partial void InstalledAppsEntryUpdateFailed(this ILogger logger, Exception exception);

    // ── Persistence (6xxx) ───────────────────────────────────────────────────

    [LoggerMessage(6001, LogLevel.Error, "Transaction rollback failed after a holiday save error.")]
    public static partial void HolidayRollbackFailed(this ILogger logger, Exception exception);

    [LoggerMessage(6002, LogLevel.Information, "Database is up to date; no migrations to apply")]
    public static partial void DatabaseUpToDate(this ILogger logger);

    [LoggerMessage(6003, LogLevel.Information, "Migrating database: {Pending} pending migrations")]
    public static partial void MigrationStarted(this ILogger logger, int pending);

    [LoggerMessage(6004, LogLevel.Information, "Database migrated: {Pending} migrations applied in {ElapsedMs} ms")]
    public static partial void MigrationCompleted(this ILogger logger, int pending, long elapsedMs);

    [LoggerMessage(6005, LogLevel.Error, "Database migration timed out after {TimeoutSeconds} s with {Pending} pending migrations; another Rentier instance probably kept migrating the same database")]
    public static partial void MigrationTimedOut(this ILogger logger, int timeoutSeconds, int pending);

    [LoggerMessage(6008, LogLevel.Warning, "Removed a stale migration lock left in __EFMigrationsLock by an interrupted migration")]
    public static partial void StaleMigrationLockRemoved(this ILogger logger);

    [LoggerMessage(6009, LogLevel.Information, "Another Rentier instance is migrating the database; waiting for it to finish")]
    public static partial void MigrationWaitingForOtherInstance(this ILogger logger);

    [LoggerMessage(6006, LogLevel.Warning, "SQLite write-ahead logging could not be enabled; the database stays in {JournalMode} journal mode, so concurrent writes wait longer")]
    public static partial void WriteAheadLoggingNotEnabled(this ILogger logger, string journalMode);

    [LoggerMessage(6007, LogLevel.Warning, "Enabling SQLite write-ahead logging failed; the database keeps its current journal mode")]
    public static partial void WriteAheadLoggingFailed(this ILogger logger, Exception exception);
}
