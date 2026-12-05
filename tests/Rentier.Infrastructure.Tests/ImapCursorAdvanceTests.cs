using FluentAssertions;
using MailKit;
using MailKit.Search;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Sync;
using Xunit;

namespace Rentier.Infrastructure.Tests;

/// <summary>
/// Pure tests for the cursor rules of <see cref="ImapMailboxSyncService"/>: an importer's UID cursor
/// must never move past a message that failed (an incremental sync only searches UIDs above it),
/// UIDs from before a UIDVALIDITY change, or for an importer that has not synced, must not be used,
/// and only a run that searched everything the importer still needed may set a cursor.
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
        var next = ImapMailboxSyncService.NextImporterUid(50, null, true, maxUid: 120, lowestFailedUid: null, incomplete: false);

        next.Should().Be(120);
    }

    [Fact]
    public void NextImporterUid_NoMessagesProcessed_KeepsPreviousUid()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, null, true, maxUid: null, lowestFailedUid: null, incomplete: false);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_LowerUidFailedHigherSucceeded_CapsCursorJustBelowFailedUid()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, null, true, maxUid: 101, lowestFailedUid: 100, incomplete: false);

        next.Should().Be(99);
    }

    [Fact]
    public void NextImporterUid_FailedUidAboveHighestProcessed_AdvancesToHighestProcessed()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, null, true, maxUid: 80, lowestFailedUid: 90, incomplete: false);

        next.Should().Be(80);
    }

    [Fact]
    public void NextImporterUid_FirstSearchedUidFailed_DoesNotMoveCursorBackwards()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, null, true, maxUid: 60, lowestFailedUid: 51, incomplete: false);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_NoCursorAndMessageFailed_SetsUidCursorBelowFailure()
    {
        // A date-based catch-up must not be followed by a cursor past the failed message.
        var next = ImapMailboxSyncService.NextImporterUid(null, null, true, maxUid: 12, lowestFailedUid: 7, incomplete: false);

        next.Should().Be(6);
    }

    [Fact]
    public void NextImporterUid_ImporterFailedAsAWhole_KeepsPreviousUid()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, null, true, maxUid: 120, lowestFailedUid: null, incomplete: true);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_NoCursorAndNothingFound_StaysUnset()
    {
        var next = ImapMailboxSyncService.NextImporterUid(null, null, true, maxUid: null, lowestFailedUid: null, incomplete: false);

        next.Should().BeNull();
    }

    [Fact]
    public void NextImporterUid_DateReplayWithoutCursor_DoesNotSetOne()
    {
        // The replay did not search the catch-up window, so a cursor would skip the mail before it.
        var next = ImapMailboxSyncService.NextImporterUid(null, null, coversCatchUp: false, maxUid: 30, lowestFailedUid: null, incomplete: false);

        next.Should().BeNull();
    }

    [Fact]
    public void NextImporterUid_DateReplayWithCursor_KeepsCursor()
    {
        var next = ImapMailboxSyncService.NextImporterUid(50, null, coversCatchUp: false, maxUid: 120, lowestFailedUid: null, incomplete: false);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_LegacyCursorAfterCatchUp_BindsHighestFoundUid()
    {
        // The folder may have been renumbered: the legacy UID is not a floor for the new cursor.
        var next = ImapMailboxSyncService.NextImporterUid(null, 48_000, true, maxUid: 50, lowestFailedUid: null, incomplete: false);

        next.Should().Be(50);
    }

    [Fact]
    public void NextImporterUid_LegacyCursorAndNothingFound_ClearsIt()
    {
        var next = ImapMailboxSyncService.NextImporterUid(null, 48_000, true, maxUid: null, lowestFailedUid: null, incomplete: false);

        next.Should().BeNull();
    }

    [Fact]
    public void NextImporterUid_LegacyCursorAndOldFailureStillFails_CapsBelowIt()
    {
        var next = ImapMailboxSyncService.NextImporterUid(null, 29, true, maxUid: 60, lowestFailedUid: 30, incomplete: false);

        next.Should().Be(29);
    }

    [Fact]
    public void NextImporterUid_LegacyCursorAndImporterFailedAsAWhole_KeepsLegacyCursor()
    {
        var next = ImapMailboxSyncService.NextImporterUid(null, 48_000, true, maxUid: null, lowestFailedUid: null, incomplete: true);

        next.Should().Be(48_000);
    }

    [Fact]
    public void NextImporterUid_LegacyCursorAndDateReplay_KeepsLegacyCursor()
    {
        var next = ImapMailboxSyncService.NextImporterUid(null, 48_000, coversCatchUp: false, maxUid: 50, lowestFailedUid: null, incomplete: false);

        next.Should().Be(48_000);
    }

    // ── NextMailboxCursor ──────────────────────────────────────────────────

    [Fact]
    public void NextMailboxCursor_AllImportersSettled_RecordsTodayHighestUidAndUidValidity()
    {
        var next = ImapMailboxSyncService.NextMailboxCursor(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50, 7), TODAY, highestImporterUid: 120, uidValidity: 8, keepDate: false);

        next.Should().Be(new MailboxCursor.SyncedTo(TODAY, 120, 8));
    }

    [Fact]
    public void NextMailboxCursor_KeepDate_KeepsDateButRecordsUidAndUidValidity()
    {
        // The date is the floor of a pending catch-up; the UIDVALIDITY must still match the
        // importer cursors that were just saved.
        var next = ImapMailboxSyncService.NextMailboxCursor(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50, 7), TODAY, highestImporterUid: 60, uidValidity: 8, keepDate: true);

        next.Should().Be(new MailboxCursor.SyncedTo(LAST_SYNC, 60, 8));
    }

    [Fact]
    public void NextMailboxCursor_NeverSyncedAndKeepDate_StaysNeverSynced()
    {
        var next = ImapMailboxSyncService.NextMailboxCursor(
            MailboxCursor.NeverSynced.Instance, TODAY, highestImporterUid: 60, uidValidity: 8, keepDate: true);

        next.Should().Be(MailboxCursor.NeverSynced.Instance);
    }

    // ── ClassifyUidCursors / SplitImporterUid ──────────────────────────────

    [Theory]
    [InlineData(null, null, nameof(ImapMailboxSyncService.UidCursorTrust.Trusted))]
    [InlineData(7L, null, nameof(ImapMailboxSyncService.UidCursorTrust.Trusted))]
    [InlineData(7L, 7L, nameof(ImapMailboxSyncService.UidCursorTrust.Trusted))]
    [InlineData(null, 8L, nameof(ImapMailboxSyncService.UidCursorTrust.Unbound))]
    [InlineData(7L, 8L, nameof(ImapMailboxSyncService.UidCursorTrust.Discarded))]
    public void ClassifyUidCursors_StoredAndCurrentUidValidity_ReturnsTrust(
        long? stored, long? current, string expected)
    {
        // Enum names, not values: the enum is internal and a public test method cannot take it.
        ImapMailboxSyncService.ClassifyUidCursors(stored, current).ToString().Should().Be(expected);
    }

    [Theory]
    [InlineData(nameof(ImapMailboxSyncService.UidCursorTrust.Trusted), 40L, null)]
    [InlineData(nameof(ImapMailboxSyncService.UidCursorTrust.Unbound), null, 40L)]
    [InlineData(nameof(ImapMailboxSyncService.UidCursorTrust.Discarded), null, null)]
    public void SplitImporterUid_Trust_ReturnsTrustedOrLegacyUid(
        string trust, long? expectedTrusted, long? expectedLegacy)
    {
        var parsed = Enum.Parse<ImapMailboxSyncService.UidCursorTrust>(trust);

        ImapMailboxSyncService.SplitImporterUid(40, parsed).Should().Be((expectedTrusted, expectedLegacy));
    }

    // ── BuildBaseQuery ─────────────────────────────────────────────────────

    [Fact]
    public void BuildBaseQuery_IncrementalWithImporterCursor_SearchesUidsAboveIt()
    {
        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), trustedUid: 40, legacyUid: null, SyncParameters.Default, TODAY);

        query.Should().BeOfType<UidSearchQuery>()
            .Which.Uids.Should().BeOfType<UniqueIdRange>()
            .Which.Min.Should().Be(new UniqueId(41));
    }

    [Fact]
    public void BuildBaseQuery_IncrementalWithoutImporterCursor_CatchesUpByLookbackDays()
    {
        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), trustedUid: null, legacyUid: null, SyncParameters.Default, TODAY);

        query.Should().BeOfType<DateSearchQuery>()
            .Which.Date.Should().Be(LOOKBACK_START.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void BuildBaseQuery_IncrementalWithoutImporterCursorAndOlderMailboxDate_CatchesUpFromMailboxDate()
    {
        var neverSyncedSince = LOOKBACK_START.AddDays(-30);

        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(neverSyncedSince, null), trustedUid: null, legacyUid: null, SyncParameters.Default, TODAY);

        query.Should().BeOfType<DateSearchQuery>()
            .Which.Date.Should().Be(neverSyncedSince.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void BuildBaseQuery_IncrementalWithLegacyCursor_SearchesUidsAboveItOrTheCatchUpWindow()
    {
        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), trustedUid: null, legacyUid: 40, SyncParameters.Default, TODAY);

        var or = query.Should().BeOfType<BinarySearchQuery>().Which;
        or.Term.Should().Be(SearchTerm.Or);
        or.Left.Should().BeOfType<UidSearchQuery>()
            .Which.Uids.Should().BeOfType<UniqueIdRange>()
            .Which.Min.Should().Be(new UniqueId(41));
        or.Right.Should().BeOfType<DateSearchQuery>()
            .Which.Date.Should().Be(LOOKBACK_START.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void BuildBaseQuery_ReplayFromDate_SearchesFromReplayDateIgnoringImporterCursor()
    {
        var replayFrom = new DateOnly(2025, 1, 1);

        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), trustedUid: 40, legacyUid: null, SyncParameters.ReplayFrom(replayFrom, TODAY), TODAY);

        query.Should().BeOfType<DateSearchQuery>()
            .Which.Date.Should().Be(replayFrom.ToDateTime(TimeOnly.MinValue));
    }

    [Fact]
    public void BuildBaseQuery_FullReplay_SearchesAll()
    {
        var query = ImapMailboxSyncService.BuildBaseQuery(
            new MailboxCursor.SyncedTo(LAST_SYNC, 50), trustedUid: 40, legacyUid: null, new SyncParameters(Domain.Enums.SyncMode.FullReplay), TODAY);

        query.Should().BeSameAs(SearchQuery.All);
    }
}
