using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Logging;

namespace Rentier.Infrastructure.Sync;

/// <summary>
/// Connects to an IMAP mailbox, finds matching email attachments for each importer,
/// and persists them as Report entities ready for processing.
/// </summary>
/// <remarks>
/// Each importer keeps its own UID cursor (<see cref="Importer.LastSyncedUid"/>), so an importer
/// added later still finds the statements that arrived before it. All UIDs are tied to the
/// folder's UIDVALIDITY, recorded on the mailbox cursor; when it changes they are discarded.
/// </remarks>
public class ImapMailboxSyncService(
    IReportRepository reportRepository,
    IMailboxRepository mailboxRepository,
    IImporterRepository importerRepository,
    ICredentialStore credentialStore,
    TimeProvider timeProvider,
    ILogger<ImapMailboxSyncService> logger)
    : IMailboxSyncService
{
    // Logging rule for this class: ids, counts and UIDs only. Never the host, username, subject,
    // attachment name or an exception message built from them.
    private readonly ILogger<ImapMailboxSyncService> _logger = logger;

    /// <summary>Seam for unit tests — override to return a pre-configured or mocked client.</summary>
    protected virtual ImapClient CreateClient() => new ImapClient();

    public async Task<Result<SyncResult, Error>> SyncAsync(
        Mailbox mailbox,
        IReadOnlyList<Importer> importers,
        SyncParameters parameters,
        IProgress<SyncProgressEntry>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(mailbox);
        ArgumentNullException.ThrowIfNull(importers);

        _logger.MailboxSyncStarted(mailbox.Id, importers.Count);

        var credResult = await credentialStore.GetCredentialAsync(
            CredentialKeys.MailboxPassword(mailbox.Id), ct);

        if (!credResult.IsSuccess)
        {
            _logger.MailboxPasswordUnavailable(mailbox.Id, credResult.Error.Code);
            return Result<SyncResult, Error>.Failure(credResult.Error);
        }

        var password = credResult.Value;

        var errors = new List<string>();
        var reportsCreated = 0;

        try
        {
            using var client = CreateClient();
            await client.ConnectAsync(mailbox.Host, mailbox.Port, SecureSocketOptions.SslOnConnect, ct);
            await client.AuthenticateAsync(mailbox.Username, password, ct);

            var inbox = client.Inbox;
            await inbox.OpenAsync(FolderAccess.ReadOnly, ct);

            var cursor = mailbox.Cursor;
            var (storedUidValidity, currentUidValidity) = ReadUidValidity(cursor, inbox);
            var uidCursorsValid = UidCursorsStillValid(storedUidValidity, currentUidValidity);
            if (!uidCursorsValid)
                _logger.MailboxUidValidityChanged(mailbox.Id, storedUidValidity!.Value, currentUidValidity!.Value);

            long? highestImporterUid = null;
            var anyImporterIncomplete = false;
            var utcNow = timeProvider.GetUtcNow();
            var utcToday = DateOnly.FromDateTime(utcNow.UtcDateTime);

            // Process each importer within this mailbox. A single importer's failure is
            // recorded in `errors` and does not abort the remaining importers.
            foreach (var importer in importers)
            {
                ct.ThrowIfCancellationRequested();

                // A UID from before a UIDVALIDITY change names a different (or no) message now.
                var importerUid = uidCursorsValid ? importer.LastSyncedUid : null;
                var baseQuery = BuildBaseQuery(cursor, importerUid, parameters, utcToday);
                var importerResult = await ProcessImporterAsync(inbox, importer, baseQuery, progress, ct);

                reportsCreated += importerResult.ReportsCreated;
                errors.AddRange(importerResult.Errors);
                anyImporterIncomplete |= importerResult.Incomplete;

                // The importer's cursor must never move past a message that failed: an incremental
                // sync only searches UIDs above it, so a skipped message (and its income) would be
                // lost for good.
                var nextUid = NextImporterUid(
                    importerUid, importerResult.MaxUid, importerResult.LowestFailedUid, importerResult.Incomplete);
                highestImporterUid = HigherUid(highestImporterUid, nextUid);

                // Saved before the mailbox's UIDVALIDITY below: if the run stops in between, the
                // next run sees a "changed" UIDVALIDITY and re-scans by date (safe), never the
                // reverse (an old-UIDVALIDITY cursor trusted under the new one).
                await SaveImporterCursorAsync(importer, nextUid, ct);
            }

            await inbox.CloseAsync(expunge: false, ct);
            await client.DisconnectAsync(quit: true, ct);

            // Cursor dates are UTC calendar dates, consistent with email dates (normalised to UTC below).
            mailbox.UpdateCursor(NextMailboxCursor(
                cursor, utcToday, highestImporterUid, currentUidValidity ?? storedUidValidity, anyImporterIncomplete));
            await mailboxRepository.UpdateAsync(mailbox, ct);

            _logger.MailboxSyncFinished(mailbox.Id, reportsCreated, errors.Count);
            return Result<SyncResult, Error>.Success(new SyncResult(reportsCreated, errors));
        }
        // Boundary translation: MailKit surfaces connection, protocol, authentication and
        // socket failures through unrelated exception hierarchies, so everything except caller
        // cancellation (an internal timeout is not one) becomes an infrastructure Result failure.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.MailboxSyncFailed(ex, mailbox.Id);
            return Result<SyncResult, Error>.Failure(
                Error.Infrastructure($"IMAP sync failed for mailbox {mailbox.Id}: {ex.Message}"));
        }
    }

    /// <summary>
    /// The UIDVALIDITY the stored cursors belong to and the one the server reports now; null when
    /// unknown. RFC 3501: UIDVALIDITY is a non-zero 32-bit value, so 0 means the server sent none.
    /// </summary>
    private static (long? Stored, long? Current) ReadUidValidity(MailboxCursor cursor, IMailFolder inbox)
    {
        var stored = cursor is MailboxCursor.SyncedTo synced ? synced.UidValidity : null;
        var current = inbox.UidValidity == 0 ? (long?)null : inbox.UidValidity;
        return (stored, current);
    }

    private static long? HigherUid(long? a, long? b) => a is null || b > a ? b : a;

    /// <summary>
    /// Records and persists the importer's new cursor when it changed. Not saved (and logged) when
    /// the importer was edited or deleted during the sync: that edit already cleared the cursor.
    /// </summary>
    private async Task SaveImporterCursorAsync(Importer importer, long? nextUid, CancellationToken ct)
    {
        if (nextUid == importer.LastSyncedUid)
            return;

        importer.RecordSyncedUid(nextUid);
        if (!await importerRepository.UpdateSyncedUidAsync(importer, ct))
            _logger.ImporterCursorNotSaved(importer.Id);
    }

    /// <summary>
    /// Whether UIDs recorded under <paramref name="stored"/> still name the same messages. Only a
    /// known value that differs from the server's invalidates them; an unknown value on either side
    /// (a cursor saved before UIDVALIDITY was tracked, or a server that does not report it) keeps
    /// the UID cursors, so a message still held back by a failure is not dropped from the retry.
    /// </summary>
    internal static bool UidCursorsStillValid(long? stored, long? current) =>
        stored is null || current is null || stored == current;

    /// <summary>
    /// The importer's UID cursor after a sync, from its cursor before it (null after a UIDVALIDITY
    /// change or for a new importer).
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>An importer that failed as a whole (invalid regex, failed search) has an unknown set
    /// of unprocessed messages, so its cursor is left unchanged and the next run re-scans them.</item>
    /// <item>A failed message caps the cursor just below it, so the next incremental run retries
    /// it. Messages above it that did succeed are re-scanned but skipped as already imported
    /// (reports are de-duplicated by importer and name).</item>
    /// </list>
    /// A message that fails permanently therefore holds the cursor back (and is reported as an
    /// error on every run) rather than being skipped silently.
    /// </remarks>
    internal static long? NextImporterUid(long? previousUid, long? maxUid, long? lowestFailedUid, bool incomplete)
    {
        if (incomplete)
            return previousUid;

        if (lowestFailedUid is { } failed)
        {
            var cappedUid = failed - 1;
            var uid = maxUid is { } max && max < cappedUid ? max : cappedUid;
            return previousUid is { } prev && uid < prev ? prev : uid;
        }

        return maxUid ?? previousUid;
    }

    /// <summary>
    /// The mailbox cursor to save after a sync: today's date, the highest importer UID cursor, and
    /// the folder's UIDVALIDITY those UIDs belong to.
    /// </summary>
    /// <remarks>
    /// When an importer failed as a whole the date is kept, because it is the floor of that
    /// importer's date-based catch-up on a mailbox that has never synced.
    /// </remarks>
    internal static MailboxCursor NextMailboxCursor(
        MailboxCursor current, DateOnly today, long? highestImporterUid, long? uidValidity, bool anyImporterIncomplete)
    {
        if (!anyImporterIncomplete)
            return new MailboxCursor.SyncedTo(today, highestImporterUid, uidValidity);

        return current is MailboxCursor.SyncedTo synced
            ? synced with { Uid = highestImporterUid, UidValidity = uidValidity }
            : current;
    }

    /// <summary>
    /// Searches the inbox for messages matching a single importer's filters and processes
    /// their attachments. Any failure (regex compile, search, or a specific message) is
    /// captured in <see cref="ImporterSyncResult.Errors"/> rather than thrown, so one bad
    /// importer or message never aborts the rest of the sync.
    /// </summary>
    private async Task<ImporterSyncResult> ProcessImporterAsync(
        IMailFolder inbox,
        Importer importer,
        SearchQuery baseQuery,
        IProgress<SyncProgressEntry>? progress,
        CancellationToken ct)
    {
        var errors = new List<string>();
        var reportsCreated = 0;
        long? maxUid = null;
        long? lowestFailedUid = null;
        var incomplete = false;

        try
        {
            // Built once per importer rather than on every filename check. The match timeout
            // turns a pathological user pattern into a per-message error instead of a hang.
            Regex? attachmentRegex = string.IsNullOrEmpty(importer.AttachmentRegex)
                ? null
                : AttachmentPattern.Create(importer.AttachmentRegex);

            var importerQuery = ComposeImporterQuery(baseQuery, importer);
            var uids = await inbox.SearchAsync(importerQuery, ct);
            var total = uids.Count;
            var processed = 0;
            _logger.ImporterMessagesMatched(importer.Id, total);

            foreach (var uid in uids)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    _logger.ImporterProcessingMessage(importer.Id, uid.Id);
                    var message = await inbox.GetMessageAsync(uid, ct);
                    var subject = message.Subject ?? string.Empty;
                    processed++;
                    progress?.Report(new SyncProgressEntry(
                        timeProvider.GetLocalNow(),
                        $"Downloading email {processed}/{total}: {subject}",
                        SyncProgressSeverity.Info));

                    await ProcessAttachmentsAsync(
                        message, importer, uid, subject, attachmentRegex, () => reportsCreated++, ct);

                    // Track the highest UID seen for this importer
                    if (maxUid == null || uid.Id > maxUid.Value)
                        maxUid = uid.Id;
                }
                // Per-message isolation: one bad message is recorded and the rest continue.
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _logger.ImporterMessageFailed(ex, importer.Id, uid.Id);
                    errors.Add($"Importer {importer.Id} UID {uid.Id}: {ex.Message}");
                    if (lowestFailedUid == null || uid.Id < lowestFailedUid.Value)
                        lowestFailedUid = uid.Id;
                }
            }
        }
        // Per-importer isolation (invalid regex, failed search): recorded, other importers continue.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.ImporterFailed(ex, importer.Id);
            errors.Add($"Importer {importer.Id}: {ex.Message}");
            incomplete = true;
        }

        return new ImporterSyncResult(reportsCreated, maxUid, errors, lowestFailedUid, incomplete);
    }

    /// <summary>
    /// Finds attachments on a single message that match the importer's attachment regex
    /// and persists any not already recorded for this importer. Invokes
    /// <paramref name="onReportCreated"/> immediately after each report is persisted so
    /// the caller's running count reflects reports already saved even if a later
    /// attachment on the same message throws.
    /// </summary>
    private async Task ProcessAttachmentsAsync(
        MimeMessage message,
        Importer importer,
        UniqueId uid,
        string subject,
        Regex? attachmentRegex,
        Action onReportCreated,
        CancellationToken ct)
    {
        foreach (var attachment in message.Attachments.OfType<MimePart>())
        {
            var filename = attachment.FileName
                ?? attachment.ContentType.Name
                ?? string.Empty;

            if (string.IsNullOrEmpty(filename))
                continue;

            // attachmentRegex is null when AttachmentRegex is empty → skip all attachments
            if (attachmentRegex is null || !attachmentRegex.IsMatch(filename))
                continue;

            var rawDate = message.Date;
            // Guard against missing/default Date header (MimeKit returns DateTimeOffset.MinValue).
            // Use Unix epoch as a stable sentinel so the report name is deterministic
            // across replays — the current time would produce a different name each run.
            var emailDate = rawDate == default
                ? DateOnly.FromDateTime(DateTime.UnixEpoch)
                : DateOnly.FromDateTime(rawDate.UtcDateTime);
            var reportName = BuildReportName(emailDate, subject, filename);

            var exists = await reportRepository.ExistsByImporterAndNameAsync(
                importer.Id, reportName, ct);
            if (exists)
                continue;

            using var ms = new MemoryStream();
            if (attachment.Content != null)
                await attachment.Content.DecodeToAsync(ms, ct);
            var content = ms.ToArray();

            var report = Report.Create(
                importer.Id, reportName, content, uid.Id,
                importDate: timeProvider.GetLocalToday(), emailDate: emailDate);
            await reportRepository.AddAsync(report, ct);
            onReportCreated();
        }
    }

    /// <summary>
    /// Per-importer outcome of <see cref="ProcessImporterAsync"/>: reports created, the highest UID
    /// processed, any errors, the lowest UID that failed, and whether the importer failed as a
    /// whole (<see cref="Incomplete"/>: its unprocessed messages are unknown).
    /// </summary>
    private readonly record struct ImporterSyncResult(
        int ReportsCreated, long? MaxUid, IReadOnlyList<string> Errors, long? LowestFailedUid, bool Incomplete);

    /// <summary>
    /// The search for one importer before its From/Subject filters are added.
    /// </summary>
    /// <remarks>
    /// An incremental run searches the UIDs above the importer's cursor. An importer without a
    /// usable cursor (new, filters changed, or the folder's UIDVALIDITY changed) is caught up by
    /// date instead: <see cref="Mailbox.DEFAULT_LOOKBACK_DAYS"/> days back, or from the mailbox's
    /// cursor date when that is earlier (a mailbox that has not synced since it was added).
    /// </remarks>
    internal static SearchQuery BuildBaseQuery(
        MailboxCursor cursor, long? importerUid, SyncParameters parameters, DateOnly utcToday)
    {
        var effectiveDate = parameters.GetEffectiveStartDate(cursor);

        // For FullReplay mode with no date, fetch all
        if (effectiveDate == null && parameters.Mode == Domain.Enums.SyncMode.FullReplay)
            return SearchQuery.All;

        var lookbackStart = utcToday.AddDays(-Mailbox.DEFAULT_LOOKBACK_DAYS);

        if (parameters.Mode == Domain.Enums.SyncMode.Incremental)
        {
            if (importerUid is { } uid)
            {
                return SearchQuery.Uids(
                    new UniqueIdRange(new UniqueId((uint)(uid + 1)), UniqueId.MaxValue));
            }

            var catchUpStart = effectiveDate is { } cursorDate && cursorDate < lookbackStart
                ? cursorDate
                : lookbackStart;
            return SearchQuery.DeliveredAfter(catchUpStart.ToDateTime(TimeOnly.MinValue));
        }

        // ReplayFromDate
        return SearchQuery.DeliveredAfter((effectiveDate ?? lookbackStart).ToDateTime(TimeOnly.MinValue));
    }

    private static SearchQuery ComposeImporterQuery(SearchQuery baseQuery, Importer importer)
    {
        var query = baseQuery;

        if (!string.IsNullOrEmpty(importer.FromFilter))
            query = SearchQuery.And(query, SearchQuery.FromContains(importer.FromFilter));

        if (!string.IsNullOrEmpty(importer.SubjectFilter))
            query = SearchQuery.And(query, SearchQuery.SubjectContains(importer.SubjectFilter));

        return query;
    }

    /// <summary>
    /// Builds a report name from the email date, subject and attachment filename,
    /// truncated to 500 characters for the database constraint.
    /// </summary>
    internal static string BuildReportName(DateOnly emailDate, string subject, string filename)
    {
        var raw = $"{emailDate:yyyy-MM-dd}_{subject}_{filename}";
        return raw.Length > 500 ? raw[..500] : raw;
    }
}
