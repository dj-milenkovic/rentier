using System.Globalization;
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
/// A UID cursor is only ever set by a run that searched everything the importer still needed:
/// a date replay leaves it as it was.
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
            var trust = ClassifyUidCursors(storedUidValidity, currentUidValidity);
            if (trust == UidCursorTrust.Discarded)
                _logger.MailboxUidValidityChanged(mailbox.Id, storedUidValidity!.Value, currentUidValidity!.Value);
            else if (trust == UidCursorTrust.Unbound)
                _logger.MailboxUidValidityNotRecorded(mailbox.Id);

            // Only an incremental run or a full replay searches everything an importer still needs
            // (above its cursor, or its whole catch-up window); a date replay searches what the
            // user picked, so it must not set a cursor.
            var coversCatchUp = parameters.Mode != Domain.Enums.SyncMode.ReplayFromDate;
            long? highestImporterUid = null;
            var keepMailboxDate = false;
            var keepUidValidityUnknown = false;
            var utcNow = timeProvider.GetUtcNow();
            var utcToday = DateOnly.FromDateTime(utcNow.UtcDateTime);

            // Process each importer within this mailbox. A single importer's failure is
            // recorded in `errors` and does not abort the remaining importers.
            foreach (var importer in importers)
            {
                ct.ThrowIfCancellationRequested();

                var (trustedUid, legacyUid) = SplitImporterUid(importer.LastSyncedUid, trust);
                var baseQuery = BuildBaseQuery(cursor, trustedUid, legacyUid, parameters, utcToday);
                var importerResult = await ProcessImporterAsync(inbox, importer, baseQuery, progress, ct);

                reportsCreated += importerResult.ReportsCreated;
                errors.AddRange(importerResult.Errors);

                // The importer's cursor must never move past a message that failed: an incremental
                // sync only searches UIDs above it, so a skipped message (and its income) would be
                // lost for good.
                var nextUid = NextImporterUid(
                    trustedUid, legacyUid, coversCatchUp,
                    importerResult.MaxUid, importerResult.LowestFailedUid, importerResult.Incomplete);
                highestImporterUid = HigherUid(highestImporterUid, nextUid);

                // The mailbox date is the floor of a date-based catch-up, so it stays while an
                // importer that needs one has not had it.
                var settled = coversCatchUp && !importerResult.Incomplete;
                keepMailboxDate |= importerResult.Incomplete || (!settled && trustedUid is null);
                // A pre-UIDVALIDITY cursor that was kept is still unbound: recording the current
                // UIDVALIDITY now would make the next run trust it.
                keepUidValidityUnknown |= !settled && legacyUid is not null;

                // Saved before the mailbox's UIDVALIDITY below: if the run stops in between, the
                // next run sees a "changed" UIDVALIDITY and re-scans by date (safe), never the
                // reverse (an old-UIDVALIDITY cursor trusted under the new one).
                await SaveImporterCursorAsync(importer, mailbox, nextUid, ct);
            }

            await inbox.CloseAsync(expunge: false, ct);
            await client.DisconnectAsync(quit: true, ct);

            // Cursor dates are UTC calendar dates, consistent with email dates (normalised to UTC below).
            var uidValidity = keepUidValidityUnknown ? storedUidValidity : currentUidValidity ?? storedUidValidity;
            mailbox.UpdateCursor(NextMailboxCursor(cursor, utcToday, highestImporterUid, uidValidity, keepMailboxDate));
            if (!await mailboxRepository.UpdateCursorAsync(mailbox, ct))
                _logger.MailboxCursorNotSaved(mailbox.Id);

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
    /// the importer or its mailbox connection was edited, or the importer deleted, during the
    /// sync: that edit already cleared the cursor.
    /// </summary>
    private async Task SaveImporterCursorAsync(Importer importer, Mailbox mailbox, long? nextUid, CancellationToken ct)
    {
        if (nextUid == importer.LastSyncedUid)
            return;

        importer.RecordSyncedUid(nextUid);
        if (!await importerRepository.UpdateSyncedUidAsync(importer, mailbox, ct))
            _logger.ImporterCursorNotSaved(importer.Id);
    }

    /// <summary>How far the importers' stored UID cursors can be trusted in this run.</summary>
    internal enum UidCursorTrust
    {
        /// <summary>
        /// The UIDs belong to the folder's current UIDVALIDITY, or the server reports none (then
        /// nothing better is known, and dropping them would drop held-back failures from the retry).
        /// </summary>
        Trusted,

        /// <summary>The UIDVALIDITY changed: the stored UIDs name different (or no) messages now.</summary>
        Discarded,

        /// <summary>
        /// The UIDs were saved before UIDVALIDITY was tracked (an upgraded database), so it is
        /// unknown whether the folder was renumbered since. They are still searched, to retry
        /// failures they hold back, but only a date catch-up beside them binds a new cursor.
        /// </summary>
        Unbound,
    }

    /// <summary>
    /// Compares the UIDVALIDITY the stored cursors belong to with the one the server reports now.
    /// </summary>
    internal static UidCursorTrust ClassifyUidCursors(long? stored, long? current) =>
        (stored, current) switch
        {
            (_, null) => UidCursorTrust.Trusted,
            (null, _) => UidCursorTrust.Unbound,
            _ when stored == current => UidCursorTrust.Trusted,
            _ => UidCursorTrust.Discarded,
        };

    /// <summary>
    /// Splits an importer's stored cursor into a trusted UID (searched above, and a floor for the
    /// next cursor) or an unbound legacy UID (see <see cref="UidCursorTrust.Unbound"/>).
    /// </summary>
    internal static (long? Trusted, long? Legacy) SplitImporterUid(long? storedUid, UidCursorTrust trust) =>
        trust switch
        {
            UidCursorTrust.Trusted => (storedUid, null),
            UidCursorTrust.Unbound => (null, storedUid),
            _ => (null, null),
        };

    /// <summary>
    /// The importer's UID cursor after a sync.
    /// </summary>
    /// <param name="trustedUid">The cursor before the run, when it can be trusted.</param>
    /// <param name="legacyUid">An unbound cursor from before UIDVALIDITY was tracked.</param>
    /// <param name="coversCatchUp">
    /// Whether the run searched everything the importer still needed: false for a date replay.
    /// </param>
    /// <remarks>
    /// <list type="bullet">
    /// <item>A date replay, or an importer that failed as a whole (invalid regex, failed search),
    /// leaves the cursor as it was (cleared when it was discarded): what is still unsearched is
    /// unknown, so the next incremental run searches it.</item>
    /// <item>A failed message caps the cursor just below it, so the next incremental run retries
    /// it. Messages above it that did succeed are re-scanned but skipped as already imported
    /// (reports are de-duplicated by importer and name).</item>
    /// <item>A legacy cursor is never a floor: the folder may have been renumbered since, so the
    /// new cursor comes only from what this run found.</item>
    /// </list>
    /// A message that fails permanently therefore holds the cursor back (and is reported as an
    /// error on every run) rather than being skipped silently.
    /// </remarks>
    internal static long? NextImporterUid(
        long? trustedUid, long? legacyUid, bool coversCatchUp, long? maxUid, long? lowestFailedUid, bool incomplete)
    {
        if (incomplete || !coversCatchUp)
            return trustedUid ?? legacyUid;

        if (lowestFailedUid is { } failed)
        {
            var cappedUid = failed - 1;
            var uid = maxUid is { } max && max < cappedUid ? max : cappedUid;
            return trustedUid is { } prev && uid < prev ? prev : uid;
        }

        return maxUid ?? trustedUid;
    }

    /// <summary>
    /// The mailbox cursor to save after a sync: today's date, the highest importer UID cursor, and
    /// the folder's UIDVALIDITY those UIDs belong to.
    /// </summary>
    /// <remarks>
    /// <paramref name="keepDate"/> is set when an importer failed as a whole, or an importer
    /// without a UID cursor did not get its catch-up (a date replay): the date is the floor of
    /// that catch-up on a mailbox that has not synced for longer than the look-back.
    /// </remarks>
    internal static MailboxCursor NextMailboxCursor(
        MailboxCursor current, DateOnly today, long? highestImporterUid, long? uidValidity, bool keepDate)
    {
        if (!keepDate)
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

            if (await reportRepository.ExistsByImporterAndNameAsync(importer.Id, reportName, ct))
                continue;

            // A version before #225 may have saved it under a non-Gregorian year (e.g. Thai 2569).
            var legacyName = BuildLegacyReportName(emailDate, subject, filename, CultureInfo.CurrentCulture);
            if (legacyName is not null
                && await reportRepository.ExistsByImporterAndNameAsync(importer.Id, legacyName, ct))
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
    /// An incremental run searches the UIDs above the importer's trusted cursor. An importer
    /// without one (new, filters or connection changed, or the folder's UIDVALIDITY changed) is
    /// caught up by date instead: <see cref="Mailbox.DEFAULT_LOOKBACK_DAYS"/> days back, or from
    /// the mailbox's cursor date when that is earlier (a mailbox that has not synced for longer).
    /// An unbound legacy cursor gets both: the UIDs above it, to retry the failures it holds back,
    /// and the date catch-up, in case the folder was renumbered.
    /// </remarks>
    internal static SearchQuery BuildBaseQuery(
        MailboxCursor cursor, long? trustedUid, long? legacyUid, SyncParameters parameters, DateOnly utcToday)
    {
        var effectiveDate = parameters.GetEffectiveStartDate(cursor);

        // For FullReplay mode with no date, fetch all
        if (effectiveDate == null && parameters.Mode == Domain.Enums.SyncMode.FullReplay)
            return SearchQuery.All;

        var lookbackStart = utcToday.AddDays(-Mailbox.DEFAULT_LOOKBACK_DAYS);

        if (parameters.Mode == Domain.Enums.SyncMode.Incremental)
        {
            if (trustedUid is { } uid)
                return UidsAbove(uid);

            var catchUpStart = effectiveDate is { } cursorDate && cursorDate < lookbackStart
                ? cursorDate
                : lookbackStart;
            var catchUp = SearchQuery.DeliveredAfter(catchUpStart.ToDateTime(TimeOnly.MinValue));
            return legacyUid is { } legacy ? SearchQuery.Or(UidsAbove(legacy), catchUp) : catchUp;
        }

        // ReplayFromDate
        return SearchQuery.DeliveredAfter((effectiveDate ?? lookbackStart).ToDateTime(TimeOnly.MinValue));
    }

    private static SearchQuery UidsAbove(long uid) =>
        SearchQuery.Uids(new UniqueIdRange(new UniqueId((uint)(uid + 1)), UniqueId.MaxValue));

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
        // Part of the (ImporterId, ReportName) dedup key: it must not change with the OS culture (#225).
        var raw = string.Create(CultureInfo.InvariantCulture, $"{emailDate:yyyy-MM-dd}_{subject}_{filename}");
        return raw.Length > 500 ? raw[..500] : raw;
    }

    /// <summary>
    /// The name a version before #225 gave this report: it formatted the date with the OS culture,
    /// so a non-Gregorian default calendar (Thai, Persian) wrote another year. Null when that
    /// calendar is Gregorian (the name was the same). Checked so an upgrade does not import a report twice.
    /// </summary>
    /// <remarks>
    /// Uses the default calendar of <paramref name="culture"/>'s name, not the culture itself: the
    /// app may run with a Gregorian copy of the OS culture, which keeps its name.
    /// </remarks>
    internal static string? BuildLegacyReportName(DateOnly emailDate, string subject, string filename, CultureInfo culture)
    {
        var osDefault = CultureInfo.GetCultureInfo(culture.Name);
        if (osDefault.DateTimeFormat.Calendar is GregorianCalendar)
            return null;

        var raw = string.Create(osDefault, $"{emailDate:yyyy-MM-dd}_{subject}_{filename}");
        return raw.Length > 500 ? raw[..500] : raw;
    }
}
