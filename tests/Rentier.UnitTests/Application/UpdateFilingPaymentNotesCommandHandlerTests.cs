using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Handlers;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests.Application;

public sealed class UpdateFilingPaymentNotesCommandHandlerTests
{
    private const string INVALID = "Isplata\u000Bdividende";

    private readonly IFilingRepository _repo = Substitute.For<IFilingRepository>();
    private readonly UpdateFilingPaymentNotesCommandHandler _sut;

    public UpdateFilingPaymentNotesCommandHandlerTests()
    {
        _sut = new UpdateFilingPaymentNotesCommandHandler(_repo);
        _repo.TryUpdatePaymentNotesAsync(
                Arg.Any<Filing>(), Arg.Any<FilingStatus>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(true);
    }

    private Filing Stored(string? notes, FilingStatus status = FilingStatus.Init)
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "AAPL", new DateOnly(2024, 1, 15), 2821.04m, 282.10m, 423.16m, 141.06m),
            Guid.NewGuid(), new DateOnly(2024, 2, 14), new FilingProvenance(PaymentNotes: notes));
        if (status == FilingStatus.Filed)
            filing.AdvanceStatus(FilingStatus.Filed);
        _repo.GetByIdAsync(filing.Id, Arg.Any<CancellationToken>()).Returns(filing);
        return filing;
    }

    private Task<Result<VoidResult, Error>> EditAsync(Guid id, string? notes) =>
        _sut.HandleAsync(new UpdateFilingPaymentNotesCommand(id, notes), TestContext.Current.CancellationToken);

    private Task AssertNothingWrittenAsync() =>
        _repo.DidNotReceive().TryUpdatePaymentNotesAsync(
            Arg.Any<Filing>(), Arg.Any<FilingStatus>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task HandleAsync_EditableFiling_WritesTrimmedNotesAgainstCheckedValues()
    {
        var filing = Stored(INVALID, FilingStatus.Filed);

        var result = await EditAsync(filing.Id, "  Isplata dividende ");

        result.IsSuccess.Should().BeTrue();
        filing.PaymentNotes.Should().Be("Isplata dividende");
        await _repo.Received(1).TryUpdatePaymentNotesAsync(
            filing, FilingStatus.Filed, INVALID, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HandleAsync_FilingNotFound_ReturnsNotFoundWithoutWriting()
    {
        var result = await EditAsync(Guid.NewGuid(), "Notes");

        result.Error.Code.Should().Be(ErrorCodes.NOT_FOUND);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task HandleAsync_FiledFilingWithValidNotes_ReturnsLockedWithoutWriting()
    {
        var filing = Stored("Isplata", FilingStatus.Filed);

        var result = await EditAsync(filing.Id, "Other");

        result.Error.Code.Should().Be(ErrorCodes.FILING_NOTES_LOCKED);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task HandleAsync_4001Characters_ReturnsTooLongWithoutWriting()
    {
        var filing = Stored("Isplata");

        var result = await EditAsync(filing.Id, new string('A', 4001));

        result.Error.Code.Should().Be(ErrorCodes.FILING_NOTES_TOO_LONG);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task HandleAsync_PaddedTo4000Characters_Writes()
    {
        var filing = Stored("Isplata");

        var result = await EditAsync(filing.Id, " " + new string('A', 4000) + " ");

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task HandleAsync_InvalidCharacter_ReturnsPaymentNotesErrorWithoutWriting()
    {
        var filing = Stored("Isplata");

        var result = await EditAsync(filing.Id, INVALID);

        result.Error.Code.Should().Be(ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task HandleAsync_StoredFilingChangedMeanwhile_ReturnsStale()
    {
        var filing = Stored("Isplata");
        _repo.TryUpdatePaymentNotesAsync(
                Arg.Any<Filing>(), Arg.Any<FilingStatus>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(false);

        var result = await EditAsync(filing.Id, "Other");

        result.Error.Code.Should().Be(ErrorCodes.FILING_NOTES_STALE);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n\t ")]
    public async Task HandleAsync_BlankText_ClearsTheNotes(string notes)
    {
        var filing = Stored("Isplata");

        var result = await EditAsync(filing.Id, notes);

        result.IsSuccess.Should().BeTrue();
        filing.PaymentNotes.Should().BeNull();
    }

    [Fact]
    public async Task HandleAsync_CrlfInsideAndAround_KeepsInnerAndTrimsOuter()
    {
        var filing = Stored("Isplata");

        await EditAsync(filing.Id, "\r\nfirst\r\nsecond\r\n");

        filing.PaymentNotes.Should().Be("first\r\nsecond");
    }

    [Theory]
    [InlineData(3998, true)]
    [InlineData(3999, false)]
    public async Task HandleAsync_EmojiAtTheLengthLimit_CountsTwoCodeUnits(int letters, bool accepted)
    {
        var filing = Stored("Isplata");

        var result = await EditAsync(filing.Id, new string('A', letters) + "\U0001F600");

        result.IsSuccess.Should().Be(accepted);
    }

    [Theory]
    [InlineData(0xD83D, true)]
    [InlineData(0xDE00, true)]
    [InlineData(0xD83D, false)]
    [InlineData(0xDE00, false)]
    [InlineData(0xFFFE, false)]
    [InlineData(0xFFFF, false)]
    public async Task HandleAsync_UnwritableCodeUnitAtEitherEnd_IsRefused(int codeUnit, bool atStart)
    {
        var filing = Stored("Isplata");
        var bad = ((char)codeUnit).ToString();

        var result = await EditAsync(filing.Id, atStart ? bad + "text" : "text" + bad);

        result.Error.Code.Should().Be(ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task HandleAsync_SecondEditAfterRepairingFiledFiling_ReturnsLocked()
    {
        var filing = Stored(INVALID, FilingStatus.Filed);
        await EditAsync(filing.Id, "Repaired");

        var result = await EditAsync(filing.Id, "Again");

        result.Error.Code.Should().Be(ErrorCodes.FILING_NOTES_LOCKED);
    }
}
