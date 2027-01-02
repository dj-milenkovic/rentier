using FluentAssertions;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.UnitTests;

public sealed class FilingEditPaymentNotesTests
{
    private const string VALID = "Isplata";
    private const string INVALID = "Isplata\u000Bdividende";

    private static Filing Make(FilingStatus status, string? notes)
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(IncomeType.Dividend, "AAPL", new DateOnly(2024, 1, 15), 2821.04m, 282.10m, 423.16m, 141.06m),
            Guid.NewGuid(), new DateOnly(2024, 2, 14), new FilingProvenance(Ticker: "AAPL", PaymentNotes: notes));
        if (status != FilingStatus.Init)
            filing.AdvanceStatus(FilingStatus.Filed);
        if (status == FilingStatus.Paid)
            filing.AdvanceStatus(FilingStatus.Paid);
        return filing;
    }

    [Theory]
    [InlineData(FilingStatus.Init, null, true)]
    [InlineData(FilingStatus.Init, VALID, true)]
    [InlineData(FilingStatus.Init, INVALID, true)]
    [InlineData(FilingStatus.Filed, null, false)]
    [InlineData(FilingStatus.Filed, VALID, false)]
    [InlineData(FilingStatus.Filed, INVALID, true)]
    [InlineData(FilingStatus.Paid, null, false)]
    [InlineData(FilingStatus.Paid, VALID, false)]
    [InlineData(FilingStatus.Paid, INVALID, true)]
    public void AcceptsPaymentNotesEdit_StatusAndStoredNotes_MatchesRule(FilingStatus status, string? notes, bool expected)
    {
        FilingLifecycle.AcceptsPaymentNotesEdit(status, notes).Should().Be(expected);
    }

    [Theory]
    [InlineData(FilingStatus.Filed)]
    [InlineData(FilingStatus.Paid)]
    public void EditPaymentNotes_FiledOrPaidWithValidNotes_Throws(FilingStatus status)
    {
        var filing = Make(status, VALID);

        var act = () => filing.EditPaymentNotes("Other");

        act.Should().Throw<DomainException>();
        filing.PaymentNotes.Should().Be(VALID);
    }

    [Theory]
    [InlineData(FilingStatus.Filed)]
    [InlineData(FilingStatus.Paid)]
    public void EditPaymentNotes_FiledOrPaidWithInvalidNotes_ReplacesNotes(FilingStatus status)
    {
        var filing = Make(status, INVALID);

        filing.EditPaymentNotes("Isplata dividende");

        filing.PaymentNotes.Should().Be("Isplata dividende");
    }

    [Fact]
    public void EditPaymentNotes_AfterRepairOfFiled_ThrowsOnSecondEdit()
    {
        var filing = Make(FilingStatus.Filed, INVALID);
        filing.EditPaymentNotes("Isplata dividende");

        var act = () => filing.EditPaymentNotes("Again");

        act.Should().Throw<DomainException>();
    }

    [Fact]
    public void EditPaymentNotes_PaddedText_StoresTrimmed()
    {
        var filing = Make(FilingStatus.Init, VALID);

        filing.EditPaymentNotes("  Isplata dividende ");

        filing.PaymentNotes.Should().Be("Isplata dividende");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EditPaymentNotes_Blank_StoresNull(string? notes)
    {
        var filing = Make(FilingStatus.Init, VALID);

        filing.EditPaymentNotes(notes);

        filing.PaymentNotes.Should().BeNull();
    }

    [Fact]
    public void EditPaymentNotes_4000Characters_Accepts()
    {
        var filing = Make(FilingStatus.Init, VALID);

        filing.EditPaymentNotes(new string('A', 4000));

        filing.PaymentNotes.Should().HaveLength(4000);
    }

    [Fact]
    public void EditPaymentNotes_4001Characters_Throws()
    {
        var filing = Make(FilingStatus.Init, VALID);

        var act = () => filing.EditPaymentNotes(new string('A', 4001));

        act.Should().Throw<DomainException>().WithMessage("*4000*");
        filing.PaymentNotes.Should().Be(VALID);
    }

    [Fact]
    public void EditPaymentNotes_InvalidCharacter_ThrowsAndKeepsOldNotes()
    {
        var filing = Make(FilingStatus.Init, VALID);

        var act = () => filing.EditPaymentNotes("Tajna\u000Bporuka");

        act.Should().Throw<DomainException>()
            .Which.Message.Should().Contain("U+000B").And.Contain("position 6").And.NotContain("Tajna");
        filing.PaymentNotes.Should().Be(VALID);
    }

    [Fact]
    public void EditPaymentNotes_ValidText_ChangesOnlyNotes()
    {
        var filing = Make(FilingStatus.Init, VALID);
        var before = Snapshot(filing);

        filing.EditPaymentNotes("Isplata dividende");

        Snapshot(filing).Should().BeEquivalentTo(before);
    }

    private static Dictionary<string, object?> Snapshot(Filing filing) =>
        typeof(Filing).GetProperties()
            .Where(p => p.Name != nameof(Filing.PaymentNotes))
            .ToDictionary(p => p.Name, p => p.GetValue(filing));
}
