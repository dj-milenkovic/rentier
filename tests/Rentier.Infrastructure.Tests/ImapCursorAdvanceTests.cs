using FluentAssertions;
using MailKit;
using MailKit.Search;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Sync;
using Xunit;

namespace Rentier.Infrastructure.Tests;

/// <summary>
/// Pure tests for the cursor rules of <see cref="ImapMailboxSyncService"/>: an importer's UID cursor
/// must never move past a message that failed (an incremental sync only searches UIDs above it), and
/// UIDs from before a UIDVALIDITY change, or for an importer that has not synced, must not be used.
/// </summary>
public class ImapCursorAdvanceTests
{
    private static readonly DateOnly TODAY = new(2026, 11, 17);
    private static readonly DateOnly LAST_SYNC = new(2026, 11, 1);
    private static readonly DateOnly LOOKBACK_START = TODAY.AddDays(-90);

    // ── NextImporterUid ────────────────────────────────────────────────────

    [Fact]
    public void NextImporterUid_NoFailures_AdvancesToHighestProcessedUid()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, maxUid: 120, lowestFailedUid: null, incomplete: false);

        next.Should().Be(120);
    }

    [Fact]
    public void NextImporterUid_NoMessagesProcessed_KeepsPreviousUid()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, maxUid: null, lowestFailedUid: null, incomplete: false);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_LowerUidFailedHigherSucceeded_CapsCursorJustBelowFailedUid()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, maxUid: 101, lowestFailedUid: 100, incomplete: false);

        next.Should().Be(99);
    }

    [Fact]
    public void NextImporterUid_FailedUidAboveHighestProcessed_AdvancesToHighestProcessed()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, maxUid: 80, lowestFailedUid: 90, incomplete: false);

        next.Should().Be(80);
    }

    [Fact]
    public void NextImporterUid_FirstSearchedUidFailed_DoesNotMoveCursorBackwards()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, maxUid: 60, lowestFailedUid: 51, incomplete: false);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_NoCursorAndMessageFailed_SetsUidCursorBelowFailure()
    {
        // A date-based catch-up must not be followed by a cursor past the failed message.
        var next = ImapMailboxSyncService.NextImporterUid(null, maxUid: 12, lowestFailedUid: 7, incomplete: false);

        next.Should().Be(6);
    }

    [Fact]
    public void NextImporterUid_ImporterFailedAsAWhole_KeepsPreviousUid()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, maxUid: 120, lowestFailedUid: null, incomplete: true);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_NoCursorAndNothingFound_StaysUnset()
    {
        var next = ImapMailboxSyncService.NextImporterUid(null, maxUid: null, lowestFailedUid: null, incomplete: false);

        next.Should().BeNull();
    }

    // ── NextMailboxCursor ──────────────────────────────────────────────────

    [Fact]
    public void NextMailboxCursor_AllImportersComplete_RecordsTodayHighestUidAndUidValidity()
    {
        var next = ImapMailboxSyncService.NextMailboxCursor(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50, 7), TODAY, highestImporterUid: 120, uidValidity: 8, anyImporterIncomplete: false);

        next.Should().Be(new MailboxCursor.SyncedTo(TODAY, 120, 8));
    }

    [Fact]
    public void NextMailboxCursor_ImporterFailedAsAWhole_KeepsDateButRecordsUidValidity()
    {
        // The date is the floor of a never-synced mailbox's catch-up; the UIDVALIDITY must still
        // match the importer cursors that were just saved.
        var next = ImapMailboxSyncService.NextMailboxCursor(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50, 7), TODAY, highestImporterUid: 60, uidValidity: 8, anyImporterIncomplete: true);

        next.Should().Be(new MailboxCursor.SyncedTo(LAST_SYNC, 60, 8));
    }

    [Fact]
    public void NextMailboxCursor_NeverSyncedAndImporterFailedAsAWhole_StaysNeverSynced()
    {
        var next = ImapMailboxSyncService.NextMailboxCursor(
            MailboxCursor.NeverSynced.Instance, TODAY, highestImporterUid: 60, uidValidity: 8, anyImporterIncomplete: true);

        next.Should().Be(MailboxCursor.NeverSynced.Instance);
    }

    // ── UidCursorsStillValid ───────────────────────────────────────────────

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, 8L, true)]
    [InlineData(7L, null, true)]
    [InlineData(7L, 7L, true)]
    [InlineData(7L, 8L, false)]
    public void UidCursorsStillValid_StoredAndCurrentUidValidity_OnlyAKnownChangeInvalidates(
        long? stored, long? current, bool expected)
    {
        ImapMailboxSyncService.UidCursorsStillValid(stored, current).Should().Be(expected);
    }

    // ── BuildBaseQuery ─────────────────────────────────────────────────────

    [Fact]
    public void BuildBaseQuery_IncrementalWithImporterCursor_SearchesUidsAboveIt()
    {
        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), importerUid: 40, SyncParameters.Default, TODAY);

        query.Should().BeOfType<UidSearchQuery>()
            .Which.Uids.Should().BeOfType<UniqueIdRange>()
            .Which.Min.Should().Be(new UniqueId(41));
    }

    [Fact]
    public void BuildBaseQuery_IncrementalWithoutImporterCursor_CatchesUpByLookbackDays()
    {
        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), importerUid: null, SyncParameters.Default, TODAY);

        query.Should().BeOfType<DateSearchQuery>()
            .Which.Date.Should().Be(LOOKBACK_START.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void BuildBaseQuery_IncrementalWithoutImporterCursorAndOlderMailboxDate_CatchesUpFromMailboxDate()
    {
        var neverSyncedSince = LOOKBACK_START.AddDays(-30);

        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(neverSyncedSince, null), importerUid: null, SyncParameters.Default, TODAY);

        query.Should().BeOfType<DateSearchQuery>()
            .Which.Date.Should().Be(neverSyncedSince.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void BuildBaseQuery_ReplayFromDate_SearchesFromReplayDateIgnoringImporterCursor()
    {
        var replayFrom = new DateOnly(2025, 1, 1);

        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), importerUid: 40, SyncParameters.ReplayFrom(replayFrom, TODAY), TODAY);

        query.Should().BeOfType<DateSearchQuery>()
            .Which.Date.Should().Be(replayFrom.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void BuildBaseQuery_FullReplay_SearchesAll()
    {
        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), importerUid: 40, new SyncParameters(Domain.Enums.SyncMode.FullReplay), TODAY);

        query.Should().BeSameAs(SearchQuery.All);
    }
}
