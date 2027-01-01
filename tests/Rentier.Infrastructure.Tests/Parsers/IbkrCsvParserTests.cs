using Microsoft.Extensions.Logging.Abstractions;
using System.Text;
using FluentAssertions;
using Rentier.Application.Interfaces;
using Rentier.Application.Parsing;
using Rentier.Infrastructure.Parsing;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;

namespace Rentier.Infrastructure.Tests.Parsers;

[Trait("Category", "Unit")]
public sealed class IbkrCsvParserTests
{
    private static Stream LoadFixture(string name)
    {
        var resourceName = $"Rentier.Infrastructure.Tests.Parsers.Fixtures.{name}";
        return typeof(IbkrCsvParserTests).Assembly
                   .GetManifestResourceStream(resourceName)
               ?? throw new InvalidOperationException($"Fixture not found: {resourceName}");
    }

    [Theory]
    [InlineData("AAPL(US0378331005) Cash Dividend USD 0.24 per Share", "AAPL")]
    [InlineData("MSFT(US5949181045) Dividend", "MSFT")]
    public async Task ParseAsync_DividendWithIsinInDescription_ExtractsTickerAsEntityName(
        string description, string expectedEntityName)
    {
        var csv = $"""
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-01-15,"{description}",24.00
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends[0].EntityName.Should().Be(expectedEntityName);
    }

    [Fact]
    public async Task ParseAsync_DividendWithoutIsinInDescription_UsesFullDescription()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-01-15,No ISIN Here,24.00
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends[0].EntityName.Should().Be("No ISIN Here");
    }

    [Fact]
    public async Task ParseAsync_HappyPath_ReturnsAllSectionsClean()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("happy_path.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        var value = result.Value;
        value.Dividends.Count.Should().Be(1);
        value.Dividends[0].Withholding.Should().Be(3.60m);
        value.Interest.Count.Should().Be(1);
        value.EmbeddedRates.Count.Should().Be(1);
        value.Errors.Should().BeEmpty();

        var div = value.Dividends[0];
        div.EntityName.Should().Be("AAPL");
        div.Currency.Should().Be("USD");
        div.Date.Should().Be(new DateOnly(2024, 1, 15));
        div.Amount.Should().Be(24.00m);

        var rate = value.EmbeddedRates[0];
        rate.FromCurrency.Should().Be("EUR");
        rate.ToCurrency.Should().Be("USD");
        rate.Rate.Should().Be(1.0943m);
    }

    [Fact]
    public async Task ParseAsync_MultipleDividendsSameEntity_AggregatesAmounts()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("multiple_dividends_same_entity.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends.Count.Should().Be(1);
        result.Value.Dividends[0].Amount.Should().Be(24.00m);
    }

    [Fact]
    public async Task ParseAsync_MultipleDividendsDifferentDates_ReturnsTwoRecords()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("multiple_dividends_different_dates.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends.Count.Should().Be(2);
    }

    [Fact]
    public async Task ParseAsync_MultipleWhtSameEntity_AggregatesAmounts()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("multiple_wht_same_entity.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends[0].Withholding.Should().Be(3.60m);
        result.Value.Errors.Should().BeEmpty();
    }

    /// <summary>
    /// Real-world pattern: IBKR emits two dividend rows for the same entity on the same date
    /// (a "Payment in Lieu" row and a regular cash dividend row). It also emits a separate WHT
    /// row for each. Both dividend rows must be summed into one record; both WHT rows must be
    /// summed into one record and matched to that single dividend record.
    /// </summary>
    [Fact]
    public async Task ParseAsync_RealWorldMultiplePaymentTypesPerEntity_AggregatesBothDividendAndWht()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("real_world_multiple_payment_types.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Errors.Should().BeEmpty();

        result.Value.Dividends.Count.Should().Be(1);
        result.Value.Dividends[0].EntityName.Should().Be("ACME");
        result.Value.Dividends[0].Currency.Should().Be("USD");
        result.Value.Dividends[0].Amount.Should().Be(0.35m); // 0.09 + 0.26

        result.Value.Dividends[0].Withholding.Should().Be(0.11m); // 0.03 + 0.08
    }

    /// <summary>
    /// Full custom-statement format: Total/summary rows in Dividends and WHT sections,
    /// plus the 4-column Base Currency Exchange Rate format used in custom statements.
    /// Parser must produce zero errors and extract the correct aggregated records.
    /// </summary>
    [Fact]
    public async Task ParseAsync_RealWorldCustomStatementFormat_ParsesCleanlyWithNoErrors()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("real_world_custom_statement.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Errors.Should().BeEmpty();

        result.Value.Dividends.Count.Should().Be(1);
        result.Value.Dividends[0].Amount.Should().Be(0.35m);

        result.Value.Dividends[0].Withholding.Should().Be(0.11m);

        result.Value.EmbeddedRates.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_InterestDebitCredit_ReturnsSeparateRecords()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("interest_debit_credit.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Interest.Count.Should().Be(2);
        result.Value.Interest.Should().Contain(r => r.Type == InterestType.Credit && r.Amount > 0);
        result.Value.Interest.Should().Contain(r => r.Type == InterestType.Debit && r.Amount > 0);
    }

    [Fact]
    public async Task ParseAsync_WhtCurrencyMismatch_AddsParseError()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("wht_currency_mismatch.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends[0].Withholding.Should().Be(0m);
        result.Value.Errors.Count.Should().Be(1);
        result.Value.Errors[0].Code.Should().Be("WHT_CURRENCY_MISMATCH");
    }

    [Fact]
    public async Task ParseAsync_WhtUnmatched_AddsParseError()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("wht_unmatched.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends[0].Withholding.Should().Be(0m);
        result.Value.Errors.Count.Should().Be(1);
        result.Value.Errors[0].Code.Should().Be("WHT_UNMATCHED");
    }

    [Fact]
    public async Task ParseAsync_MalformedRow_SkipsRowAndContinues()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("malformed_row.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends.Count.Should().Be(1);
        result.Value.Dividends[0].EntityName.Should().Be("MSFT");
        result.Value.Errors.Count.Should().Be(1);
        result.Value.Errors[0].Code.Should().Be("ROW_AMOUNT_INVALID");
    }

    [Fact]
    public async Task ParseAsync_EmptySections_ReturnsEmptyLists()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("empty_sections.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends.Should().BeEmpty();
        result.Value.Interest.Should().BeEmpty();
        result.Value.EmbeddedRates.Should().BeEmpty();
        result.Value.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_PositiveWhtWithNoPriorWithholding_ReportsWhtNetRefundAndDropsDividend()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-01-15,"AAPL(US0378331005) Cash Dividend",24.00
            Dividends,Total,USD,,Total,24.00
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-01-15,"AAPL(US0378331005) Cash Dividend - Tax",3.60
            Withholding Tax,Total,USD,,Total,3.60
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "WHT_NET_REFUND" && e.Severity == ParseSeverity.Error);
        result.Dividends.Should().BeEmpty();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1.0943")]
    public async Task ParseAsync_FxRateNonPositive_AddsRateError(string rate)
    {
        var csv = $"""
            Base Currency Exchange Rate,Header,FromCurrency,Date,Description,ToCurrency,ExchangeRate
            Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,{rate}
            Base Currency Exchange Rate,Total,,,Total,,
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.EmbeddedRates.Should().BeEmpty();
        result.Value.Errors.Should().ContainSingle(e => e.Code == "RATE_NON_POSITIVE");
    }

    /// <summary>
    /// Serves one readable dividend row, then fails the way a CSV library does: with an exception
    /// whose message quotes the raw record.
    /// </summary>
    private sealed class MarkerThrowingStream : Stream
    {
        private const string PREFIX =
            "Dividends,Header,Currency,Date,Description,Amount\n" +
            "Dividends,Data,USD,2024-01-15,\"ZZMARKER289(US9999999999) Cash Dividend\",4289.89\n";

        private readonly MemoryStream _prefix = new(Encoding.UTF8.GetBytes(PREFIX));

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = _prefix.Read(buffer);
            return read > 0 || buffer.IsEmpty
                ? read
                : throw new IOException("Bad record: Dividends,Data,USD,2024-01-15,ZZMARKER289,4289.89,U0000001");
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Task.FromResult(Read(buffer.AsSpan(offset, count)));

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _prefix.Dispose();
            base.Dispose(disposing);
        }
    }

    private static async Task<Rentier.Application.Common.Error> ParseErrorOfFailingReaderAsync()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = new MarkerThrowingStream();
        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);
        return result.Error;
    }

    [Fact]
    public async Task ParseAsync_ReaderThrowsWithRecordInMessage_ReturnsParseExceptionCode()
    {
        var error = await ParseErrorOfFailingReaderAsync();

        error.Code.Should().Be("PARSE_EXCEPTION");
    }

    [Fact]
    public async Task ParseAsync_ReaderThrowsWithRecordInMessage_MessageContainsNoExceptionText()
    {
        var error = await ParseErrorOfFailingReaderAsync();

        error.Message.Should().NotContainAny("ZZMARKER289", "4289.89", "US9999999999", "U0000001", "Bad record");
    }

    [Fact]
    public async Task ParseAsync_ReaderThrowsWithRecordInMessage_MessageNamesTheRecord()
    {
        var error = await ParseErrorOfFailingReaderAsync();

        error.Message.Should().MatchRegex(@"^The statement could not be read at row \d+$");
    }

    [Fact]
    public async Task ParseAsync_CsvWithNoKnownSections_ReturnsInvalidFormatError()
    {
        var csv = """
            Trades,Header,Currency,Date,Symbol,Quantity,Price
            Trades,Data,USD,2024-01-15,AAPL,10,185.00
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("INVALID_FORMAT");
    }

    [Fact]
    public async Task ParseAsync_Utf8BomPrefix_ParsesFirstSectionRow()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-01-15,AAPL(US0378331005) Cash Dividend,24.00
            """;
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        await using var stream = new MemoryStream(bytes);
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends.Should().ContainSingle().Which.Amount.Should().Be(24.00m);
    }

    [Fact]
    public async Task ParseAsync_QuotedDescriptionWithCommaAndSemicolon_KeepsFieldsAligned()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-01-15,"AAPL(US0378331005) Cash Dividend, USD 0.24; per Share",24.00
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Errors.Should().BeEmpty();
        var dividend = result.Value.Dividends.Should().ContainSingle().Subject;
        dividend.EntityName.Should().Be("AAPL");
        dividend.Amount.Should().Be(24.00m);
    }

    [Fact]
    public async Task ParseAsync_SemicolonHeavyLeadingLine_StillSplitsOnCommas()
    {
        var csv = """
            Statement,Data,Title;A;B;C;D;E;F;G;H
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-01-15,AAPL(US0378331005) Cash Dividend,24.00
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Value.Dividends.Should().ContainSingle().Which.Amount.Should().Be(24.00m);
    }

    private const string INTEREST_WITH_WHT_CSV = """
        Interest,Header,Currency,Date,Description,Amount
        Interest,Data,USD,2024-01-31,Credit Interest for Jan-2024,5.42
        Interest,Total,USD,,Total,5.42
        Withholding Tax,Header,Currency,Date,Description,Amount
        Withholding Tax,Data,USD,2024-01-31,Withholding @ 20% on Credit Interest for Jan-2024,-1.08
        Withholding Tax,Total,USD,,Total,-1.08
        """;

    [Fact]
    public async Task ParseAsync_WhtOnCreditInterest_PairsOntoInterest()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(INTEREST_WITH_WHT_CSV));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.Interest.Should().ContainSingle().Which.Withholding.Should().Be(1.08m);
    }

    [Fact]
    public async Task ParseAsync_WhtOnCreditInterest_ProducesNoErrors()
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(INTEREST_WITH_WHT_CSV));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_WhtOnCreditInterestWithoutInterest_AddsUnmatchedError()
    {
        var csv = """
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-01-31,Withholding @ 20% on Credit Interest for Jan-2024,-1.08
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.Errors.Should().ContainSingle(e => e.Code == "WHT_UNMATCHED" && e.Severity == ParseSeverity.Error);
    }

    [Fact]
    public async Task ParseAsync_MalformedDividendRow_ErrorSeverity()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("malformed_row.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.Errors.Should().ContainSingle().Which.Severity.Should().Be(ParseSeverity.Error);
    }

    [Fact]
    public async Task ParseAsync_FxRateNonPositive_WarningSeverity()
    {
        var csv = """
            Base Currency Exchange Rate,Header,FromCurrency,Date,Description,ToCurrency,ExchangeRate
            Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,-1.0943
            """;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.Errors.Should().ContainSingle().Which.Severity.Should().Be(ParseSeverity.Warning);
    }

    private static async Task<StatementParseResult> ParseAsync(string csv)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);
        return result.Value;
    }

    private static string Dividends(params string[] amounts)
        => "Dividends,Header,Currency,Date,Description,Amount\n" +
           string.Concat(amounts.Select(a => $"Dividends,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend\",{a}\n"));

    private static string Withholding(params string[] amounts)
        => "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
           string.Concat(amounts.Select(a => $"Withholding Tax,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend - US Tax\",{a}\n"));

    [Fact]
    public async Task ParseAsync_DividendReversalSameDay_NetsToZeroAndCreatesNoDividend()
    {
        var result = await ParseAsync(Dividends("10.00", "-10.00"));

        result.Dividends.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_DividendReversalSameDay_ReportsNetZeroAsWarningOnly()
    {
        var result = await ParseAsync(Dividends("10.00", "-10.00"));

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<ParseError>(e => e.Code == "DIVIDEND_NET_ZERO" && e.Severity == ParseSeverity.Warning);
    }

    [Fact]
    public async Task ParseAsync_DividendReversalThenReissue_NetsToCorrectedAmount()
    {
        var result = await ParseAsync(Dividends("10.00", "-10.00", "9.50"));

        result.Dividends.Should().ContainSingle().Which.Amount.Should().Be(9.50m);
    }

    [Fact]
    public async Task ParseAsync_DividendReversalThenReissue_ReportsNoDiagnostics()
    {
        var result = await ParseAsync(Dividends("10.00", "-10.00", "9.50"));

        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_LoneDividendReversal_ReportsNetNegativeErrorAtItsRow()
    {
        var result = await ParseAsync(Dividends("-10.00"));

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<ParseError>(e =>
                e.Code == "DIVIDEND_NET_NEGATIVE" && e.Severity == ParseSeverity.Error && e.RowNumber == 2);
    }

    [Fact]
    public async Task ParseAsync_LoneDividendReversal_CreatesNoDividend()
    {
        var result = await ParseAsync(Dividends("-10.00"));

        result.Dividends.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_PositiveWhtReversal_NetsAgainstOriginalWithholding()
    {
        // IBKR re-books withholding at a corrected rate: -3.60, +3.60 (reversal), -2.40.
        var result = await ParseAsync(Dividends("24.00") + Withholding("-3.60", "3.60", "-2.40"));

        result.Dividends.Should().ContainSingle().Which.Withholding.Should().Be(2.40m);
    }

    [Fact]
    public async Task ParseAsync_PositiveWhtReversal_ReportsNoDiagnostics()
    {
        var result = await ParseAsync(Dividends("24.00") + Withholding("-3.60", "3.60", "-2.40"));

        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_DividendAndWhtBothFullyReversed_ReportsOnlyAWarning()
    {
        var result = await ParseAsync(Dividends("24.00", "-24.00") + Withholding("-3.60", "3.60"));

        result.Errors.Should().ContainSingle().Which.Severity.Should().Be(ParseSeverity.Warning);
    }

    [Fact]
    public async Task ParseAsync_DividendFullyReversedButWhtRemains_ReportsWhtWithoutIncomeError()
    {
        var result = await ParseAsync(Dividends("24.00", "-24.00") + Withholding("-3.60"));

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<ParseError>(e => e.Code == "WHT_WITHOUT_INCOME" && e.Severity == ParseSeverity.Error);
    }

    [Fact]
    public async Task ParseAsync_UnmatchedPositiveWht_ReportsWhtUnmatched()
    {
        var csv = Dividends("24.00") + """
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-01-15,"MSFT(US5949181045) Cash Dividend - US Tax",1.00
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "WHT_UNMATCHED");
    }

    [Fact]
    public async Task ParseAsync_CreditInterestWhtReversedBeyondWithholding_ReportsWhtNetRefund()
    {
        var csv = """
            Interest,Header,Currency,Date,Description,Amount
            Interest,Data,USD,2024-01-31,Credit Interest for Jan-2024,5.42
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-01-31,Withholding @ 20% on Credit Interest for Jan-2024,-1.08
            Withholding Tax,Data,USD,2024-01-31,Withholding @ 20% on Credit Interest for Jan-2024,2.16
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "WHT_NET_REFUND");
    }

    private static string CreditInterest(params string[] amounts)
        => "Interest,Header,Currency,Date,Description,Amount\n" +
           string.Concat(amounts.Select(a => $"Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024,{a}\n"));

    private static string CreditInterestWithholding(params string[] amounts)
        => "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
           string.Concat(amounts.Select(a => $"Withholding Tax,Data,USD,2024-01-31,Withholding @ 20% on Credit Interest for Jan-2024,{a}\n"));

    [Fact]
    public async Task ParseAsync_CreditInterestWithNegativeAdjustment_NetsAmount()
    {
        var result = await ParseAsync(CreditInterest("5.42", "-1.00"));

        result.Interest.Should().ContainSingle().Which.Amount.Should().Be(4.42m);
    }

    [Fact]
    public async Task ParseAsync_CreditInterestWithNegativeAdjustment_ReportsNoDiagnostics()
    {
        var result = await ParseAsync(CreditInterest("5.42", "-1.00"));

        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_LoneCreditInterestReversal_ReportsNetNegativeErrorAtItsRow()
    {
        var result = await ParseAsync(CreditInterest("-1.00"));

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<ParseError>(e =>
                e.Code == "INTEREST_NET_NEGATIVE" && e.Severity == ParseSeverity.Error && e.RowNumber == 2);
    }

    [Fact]
    public async Task ParseAsync_LoneCreditInterestReversal_CreatesNoInterest()
    {
        var result = await ParseAsync(CreditInterest("-1.00"));

        result.Interest.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_CreditInterestFullyReversed_ReportsNetZeroAsWarningOnly()
    {
        var result = await ParseAsync(CreditInterest("5.42", "-5.42"));

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<ParseError>(e => e.Code == "INTEREST_NET_ZERO" && e.Severity == ParseSeverity.Warning);
    }

    [Fact]
    public async Task ParseAsync_CreditInterestFullyReversed_CreatesNoInterest()
    {
        var result = await ParseAsync(CreditInterest("5.42", "-5.42"));

        result.Interest.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_CreditInterestFullyReversedButWhtRemains_ReportsWhtWithoutIncomeError()
    {
        var result = await ParseAsync(CreditInterest("5.42", "-5.42") + CreditInterestWithholding("-1.08"));

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<ParseError>(e => e.Code == "WHT_WITHOUT_INCOME" && e.Severity == ParseSeverity.Error);
    }

    [Fact]
    public async Task ParseAsync_CreditInterestAndWhtBothFullyReversed_ReportsOnlyAWarning()
    {
        var result = await ParseAsync(CreditInterest("5.42", "-5.42") + CreditInterestWithholding("-1.08", "1.08"));

        result.Errors.Should().ContainSingle().Which.Severity.Should().Be(ParseSeverity.Warning);
    }

    [Fact]
    public async Task ParseAsync_DebitInterestRows_SumAsPositiveAmount()
    {
        var csv = """
            Interest,Header,Currency,Date,Description,Amount
            Interest,Data,USD,2024-01-31,USD Debit Interest for Jan-2024,-3.20
            Interest,Data,USD,2024-01-31,USD Debit Interest for Jan-2024,-1.00
            """;

        var result = await ParseAsync(csv);

        result.Interest.Should().ContainSingle(r => r.Type == InterestType.Debit)
            .Which.Amount.Should().Be(4.20m);
    }

    [Fact]
    public async Task ParseAsync_DebitInterestRows_ReportNoDiagnostics()
    {
        var csv = """
            Interest,Header,Currency,Date,Description,Amount
            Interest,Data,USD,2024-01-31,USD Debit Interest for Jan-2024,-3.20
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData("\"1,234.56\"", "1234.56")]
    [InlineData("24.00", "24.00")]
    [InlineData("24", "24")]
    public async Task ParseAsync_IbkrAmountFormat_IsAccepted(string cell, string expected)
    {
        var result = await ParseAsync(Dividends(cell));

        result.Dividends.Should().ContainSingle()
            .Which.Amount.Should().Be(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("(5.00)")]
    [InlineData("$5.00")]
    [InlineData("1E3")]
    [InlineData("5.00-")]
    [InlineData("€5.00")]
    public async Task ParseAsync_NonIbkrAmountFormat_ReportsRowAmountInvalid(string cell)
    {
        var result = await ParseAsync(Dividends(cell));

        result.Errors.Should().ContainSingle(e => e.Code == "ROW_AMOUNT_INVALID");
    }

    [Fact]
    public async Task ParseAsync_FxRateInExponentNotation_ReportsRowAmountInvalidWarning()
    {
        var csv = """
            Base Currency Exchange Rate,Header,FromCurrency,Date,Description,ToCurrency,ExchangeRate
            Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,1.0943E0
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "ROW_AMOUNT_INVALID" && e.Severity == ParseSeverity.Warning);
    }

    private sealed class ThrowingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("disk unreadable");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => throw new IOException("disk unreadable");

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task ParseAsync_DividendWithImpossibleDate_ReportsRowDateInvalidErrorAndCreatesNoDividend()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-13-45,AAPL(US0378331005) Cash Dividend,10.00
            """;

        var result = await ParseAsync(csv);

        result.Dividends.Should().BeEmpty();
        result.Errors.Should().ContainSingle()
            .Which.Should().Match<ParseError>(e =>
                e.Code == "ROW_DATE_INVALID" && e.Severity == ParseSeverity.Error && e.RowNumber == 2);
    }

    [Theory]
    [InlineData("2024/03/01")]
    [InlineData("03/01/2024")]
    public async Task ParseAsync_DividendWithNonIsoDate_RejectsRowWithRowDateInvalid(string date)
    {
        var csv = $"""
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,{date},AAPL(US0378331005) Cash Dividend,10.00
            """;

        var result = await ParseAsync(csv);

        result.Dividends.Should().BeEmpty();
        result.Errors.Should().ContainSingle(e => e.Code == "ROW_DATE_INVALID" && e.RowNumber == 2);
    }

    [Fact]
    public async Task ParseAsync_DividendRowWithFiveFields_ReportsRowTooShort()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-03-01,AAPL
            """;

        var result = await ParseAsync(csv);

        result.Dividends.Should().BeEmpty();
        result.Errors.Should().ContainSingle(e =>
            e.Code == "ROW_TOO_SHORT" && e.Severity == ParseSeverity.Error && e.RowNumber == 2
            && e.Message.StartsWith("Dividends row", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ParseAsync_WithholdingRowWithFiveFields_ReportsRowTooShortWithWhtPrefix()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-03-01,AAPL(US0378331005) Cash Dividend,10.00
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-03-01,AAPL
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e =>
            e.Code == "ROW_TOO_SHORT" && e.Severity == ParseSeverity.Error && e.RowNumber == 4
            && e.Message.StartsWith("WHT row", StringComparison.Ordinal));
    }

    private const string INTEREST_UNKNOWN_MESSAGE =
        "Interest row is neither credit nor debit interest; its amount was not imported. If it is taxable income, file it manually.";

    /// <summary>Row 3 is the unclassifiable row; rows 4-8 are the total-row shapes of a real statement.</summary>
    private const string INTEREST_WITH_UNKNOWN_ROW_CSV = """
        Interest,Header,Currency,Date,Description,Amount
        Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024,5.42
        Interest,Data,USD,2024-01-31,USD IBKR Managed Securities (SYEP) Interest for Jan-2024,0.37
        Interest,Data,Total,,,5.79
        Interest,Data,Total in EUR,,,5.33
        Interest,Data,Total Interest in EUR,,,5.33
        Interest,Data,Total
        Interest,Total,USD,,Total,5.79
        """;

    [Fact]
    public async Task ParseAsync_InterestRowWithFiveFields_ReportsRowTooShortWithInterestPrefix()
    {
        var csv = """
            Interest,Header,Currency,Date,Description,Amount
            Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle().Which.Should().Match<ParseError>(e =>
            e.Code == "ROW_TOO_SHORT" && e.Severity == ParseSeverity.Error && e.RowNumber == 2
            && e.Message == "Interest row has 5 fields, expected >=6.");
    }

    [Fact]
    public async Task ParseAsync_InterestRowNeitherCreditNorDebit_ReportsInterestTypeUnknownErrorAtItsRow()
    {
        var result = await ParseAsync(INTEREST_WITH_UNKNOWN_ROW_CSV);

        result.Errors.Should().ContainSingle().Which.Should().Match<ParseError>(e =>
            e.Code == "INTEREST_TYPE_UNKNOWN" && e.Severity == ParseSeverity.Error && e.RowNumber == 3);
    }

    [Fact]
    public async Task ParseAsync_InterestRowNeitherCreditNorDebit_KeepsCreditInterestOfOtherRows()
    {
        var result = await ParseAsync(INTEREST_WITH_UNKNOWN_ROW_CSV);

        result.Interest.Should().ContainSingle().Which.Should().Match<InterestRecord>(i =>
            i.Type == InterestType.Credit && i.Amount == 5.42m && i.Currency == "USD");
    }

    [Theory]
    [InlineData("Interest,Data,Total,,,5.79")]
    [InlineData("Interest,Data,Total in EUR,,,5.33")]
    [InlineData("Interest,Data,Total Interest in EUR,,,5.33")]
    [InlineData("Interest,Data,Total")]
    [InlineData("Interest,Total,USD,,Total,5.79")]
    public async Task ParseAsync_InterestTotalRow_ReportsNoDiagnostics(string totalRow)
    {
        var csv = "Interest,Header,Currency,Date,Description,Amount\n" +
                  "Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024,5.42\n" +
                  totalRow;

        var result = await ParseAsync(csv);

        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_InterestRowNeitherCreditNorDebit_MessageQuotesNoStatementContent()
    {
        var result = await ParseAsync(INTEREST_WITH_UNKNOWN_ROW_CSV);

        var message = result.Errors.Single().Message;
        message.Should().Be(INTEREST_UNKNOWN_MESSAGE);
        message.Should().NotContain("SYEP").And.NotContain("0.37");
    }

    [Theory]
    [InlineData("Interest,Data", 2)]
    [InlineData("Interest,Data,USD", 3)]
    [InlineData("Interest,Data,USD,2024-01-31,USD Credit Interest for Jan-2024", 5)]
    public async Task ParseAsync_InterestRowUnderSixFieldsAndNotTotal_ReportsRowTooShortWithFieldCount(string row, int fields)
    {
        var csv = "Interest,Header,Currency,Date,Description,Amount\n" + row;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle().Which.Message.Should().Be($"Interest row has {fields} fields, expected >=6.");
    }

    [Theory]
    [InlineData("Interest,Data,USD,2024-01-31,,0.37")]
    [InlineData("Interest,Data,USD,2024-01-31,Interest for Jan-2024,0.37")]
    public async Task ParseAsync_InterestRowWithBlankOrGenericDescription_ReportsInterestTypeUnknown(string row)
    {
        var csv = "Interest,Header,Currency,Date,Description,Amount\n" + row;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle().Which.Code.Should().Be("INTEREST_TYPE_UNKNOWN");
    }

    [Fact]
    public async Task ParseAsync_InterestTotalRowInLowerCase_ReportsNoDiagnostics()
    {
        var csv = "Interest,Header,Currency,Date,Description,Amount\n" +
                  "Interest,Data,total in eur,,,5.33";

        var result = await ParseAsync(csv);

        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_InterestRowTooShortAndUnknown_ReportsOneDiagnosticPerRow()
    {
        var csv = """
            Interest,Header,Currency,Date,Description,Amount
            Interest,Data,USD,2024-01-31,USD SYEP Interest for Jan-2024
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle().Which.Code.Should().Be("ROW_TOO_SHORT");
    }

    [Fact]
    public async Task ParseAsync_WithholdingRowWithBadDate_ReportsWhtDateInvalidAndLeavesWithholdingZero()
    {
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-03-01,AAPL(US0378331005) Cash Dividend,10.00
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-13-45,AAPL(US0378331005) Cash Dividend - US Tax,-1.50
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e =>
            e.Code == "ROW_DATE_INVALID" && e.RowNumber == 4 && e.Message.StartsWith("Cannot parse WHT date", StringComparison.Ordinal));
        result.Dividends.Should().ContainSingle().Which.Withholding.Should().Be(0m);
    }

    [Fact]
    public async Task ParseAsync_StreamThrowsIOException_ReturnsParseExceptionFailure()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = new ThrowingStream();

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error.Code.Should().Be("PARSE_EXCEPTION");
    }

    [Fact]
    public async Task ParseAsync_TokenAlreadyCancelled_PropagatesOperationCanceledException()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(Dividends("10.00")));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var act = () => parser.ParseAsync(stream, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task ParseAsync_DuplicateFxRows_WarnsRateDuplicateAndLastValueWins()
    {
        var csv = """
            Base Currency Exchange Rate,Header,FromCurrency,Date,Description,ToCurrency,ExchangeRate
            Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,1.0943
            Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,1.1000
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e =>
            e.Code == "RATE_DUPLICATE" && e.Severity == ParseSeverity.Warning && e.RowNumber == 3);
        result.EmbeddedRates.Should().ContainSingle().Which.Rate.Should().Be(1.1000m);
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("sr-Latn-RS")]
    public async Task ParseAsync_LoneDividendReversalUnderNonInvariantCulture_MessageUsesIsoDateAndInvariantAmount(string culture)
    {
        using var _ = new CultureScope(culture);

        var result = await ParseAsync(Dividends("-1234.56"));

        result.Errors.Should().ContainSingle(e => e.Code == "DIVIDEND_NET_NEGATIVE").Which.Message.Should().Be(
            "Dividend rows for 'AAPL' on 2024-01-15 (USD) net to -1234.56: a reversal of a dividend from an earlier statement. Correct the original filing manually.");
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("sr-Latn-RS")]
    public async Task ParseAsync_WhtWithoutIncomeUnderNonInvariantCulture_MessageUsesIsoDateAndInvariantAmount(string culture)
    {
        using var _ = new CultureScope(culture);

        var result = await ParseAsync(Dividends("24.00", "-24.00") + Withholding("-3.60"));

        result.Errors.Should().ContainSingle(e => e.Code == "WHT_WITHOUT_INCOME").Which.Message.Should().Be(
            "Dividend rows for 'AAPL' on 2024-01-15 (USD) net to zero, but 3.60 withholding remains on them.");
    }

    [Fact]
    public async Task ParseAsync_DividendReversalSameDayUnderThaiCulture_NetZeroMessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");

        var result = await ParseAsync(Dividends("10.00", "-10.00"));

        result.Errors.Should().ContainSingle(e => e.Code == "DIVIDEND_NET_ZERO").Which.Message.Should().Be(
            "Dividend rows for 'AAPL' on 2024-01-15 (USD) net to zero (fully reversed); no filing is needed.");
    }

    [Fact]
    public async Task ParseAsync_WhtNetRefundUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        var csv = """
            Dividends,Header,Currency,Date,Description,Amount
            Dividends,Data,USD,2024-01-15,"AAPL(US0378331005) Cash Dividend",24.00
            Dividends,Total,USD,,Total,24.00
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-01-15,"AAPL(US0378331005) Cash Dividend - Tax",3.60
            Withholding Tax,Total,USD,,Total,3.60
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "WHT_NET_REFUND").Which.Message.Should().Be(
            "Withholding for 'AAPL' on 2024-01-15 (USD) nets to a refund: more was reversed than withheld. Correct the original filing manually.");
    }

    [Fact]
    public async Task ParseAsync_DuplicateFxRateUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        var csv = """
            Base Currency Exchange Rate,Header,FromCurrency,Date,Description,ToCurrency,ExchangeRate
            Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,1.0943
            Base Currency Exchange Rate,Data,EUR,2024-01-15,EUR.USD 01/15/2024,USD,1.0943
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "RATE_DUPLICATE").Which.Message.Should().Be(
            "Duplicate FX rate for EUR/USD on 2024-01-15. Last value wins.");
    }

    [Fact]
    public async Task ParseAsync_UnmatchedDividendWhtUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        var csv = Dividends("24.00") + """
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-01-15,"MSFT(US5949181045) Cash Dividend - US Tax",1.00
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "WHT_UNMATCHED").Which.Message.Should().Be(
            "No dividend found for WHT entry: entity='MSFT', date=2024-01-15, currency='USD'.");
    }

    [Fact]
    public async Task ParseAsync_UnmatchedInterestWhtUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        var csv = """
            Withholding Tax,Header,Currency,Date,Description,Amount
            Withholding Tax,Data,USD,2024-01-31,Withholding @ 20% on Credit Interest for Jan-2024,-1.08
            """;

        var result = await ParseAsync(csv);

        result.Errors.Should().ContainSingle(e => e.Code == "WHT_UNMATCHED").Which.Message.Should().Be(
            "No credit interest found for interest WHT entry: date=2024-01-31, currency='USD'.");
    }

    [Fact]
    public async Task ParseAsync_WhtCurrencyMismatchUnderThaiCulture_MessageQuotesGregorianDate()
    {
        using var _ = new CultureScope("th-TH");
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("wht_currency_mismatch.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.Errors.Should().ContainSingle(e => e.Code == "WHT_CURRENCY_MISMATCH").Which.Message.Should().Be(
            "WHT currency 'EUR' does not match dividend currency for 'AAPL' on 2024-01-15.");
    }

    [Theory]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public async Task ParseAsync_LoneDividendReversalUnderHijriOrPersianCulture_MessageUsesGregorianDateAndAsciiMinus(string culture)
    {
        using var _ = new CultureScope(culture);

        var result = await ParseAsync(Dividends("-1234.56"));

        result.Errors.Should().ContainSingle(e => e.Code == "DIVIDEND_NET_NEGATIVE").Which.Message.Should().Be(
            "Dividend rows for 'AAPL' on 2024-01-15 (USD) net to -1234.56: a reversal of a dividend from an earlier statement. Correct the original filing manually.");
    }

    private const string ACCOUNT_ROW = "Account Information,Data,Account,U0000001";

    /// <summary>
    /// The synthetic statement with its Account row replaced. The row layout and the masked id are
    /// confirmed for single-account statements only; the consolidated layout is not (issue #254).
    /// </summary>
    private static async Task<StatementParseResult> ParseWithAccountRowsAsync(string accountRows)
    {
        using var reader = new StreamReader(LoadFixture("account_information.csv"));
        var csv = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        csv.Should().Contain(ACCOUNT_ROW);
        return await ParseAsync(csv.Replace(ACCOUNT_ROW, accountRows));
    }

    [Fact]
    public async Task ParseAsync_AccountInformationRow_ReturnsAccountId()
    {
        var result = await ParseWithAccountRowsAsync(ACCOUNT_ROW);

        result.AccountIds.Should().Equal("U0000001");
    }

    [Fact]
    public async Task ParseAsync_OnlyAliasShapedLikeAnId_ReturnsNoAccountIds()
    {
        var result = await ParseWithAccountRowsAsync("Account Information,Data,Account Alias,U0000001");

        result.AccountIds.Should().BeEmpty();
        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Account Information ,Data,Account,U0000002")]
    [InlineData(" Account Information, Data ,Account,U0000002")]
    [InlineData("Account Information,Data,Accounts Included,\"U0000001, U0000002\"")]
    [InlineData("Account Information,Data, accounts included ,U0000002")]
    public async Task ParseAsync_SecondAccountInUnusualRow_ReturnsBothIds(string secondRow)
    {
        var result = await ParseWithAccountRowsAsync($"{ACCOUNT_ROW}\n{secondRow}");

        result.AccountIds.Should().Equal("U0000001", "U0000002");
        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Account Type,Individual")]
    [InlineData("Account Capabilities,Margin")]
    [InlineData("Account Capabilities,Level 2 ***")]
    [InlineData("Account Alias,Štednja 2024")]
    [InlineData("Account Alias,U***01")]
    [InlineData("Account Alias,U0000009")]
    [InlineData("Account Type,U***0009")]
    [InlineData("Account ID,U0000002")]
    [InlineData("Account:,U0000002")]
    [InlineData("Account Alias")]
    [InlineData("Account Alias,")]
    [InlineData("Customer Type,U0000002")]
    public async Task ParseAsync_FieldThatListsNoAccounts_IsIgnored(string fieldAndValue)
    {
        var result = await ParseWithAccountRowsAsync($"{ACCOUNT_ROW}\nAccount Information,Data,{fieldAndValue}");

        result.AccountIds.Should().Equal("U0000001");
        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Consolidated")]
    [InlineData("U***01")]
    public async Task ParseAsync_UnreadableAccountsIncludedRow_ReportsUnreadable(string value)
    {
        var result = await ParseWithAccountRowsAsync($"{ACCOUNT_ROW}\nAccount Information,Data,Accounts Included,{value}");

        result.UnreadableAccountRows.Should().ContainSingle();
    }

    [Fact]
    public async Task ParseAsync_NameRow_IsNeverReturned()
    {
        var result = await ParseWithAccountRowsAsync("Account Information,Data,Name,U0000008");

        result.AccountIds.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_AccountHeaderRow_IsNotRead()
    {
        var result = await ParseWithAccountRowsAsync("Account Information,Header,Account,U0000001");

        result.AccountIds.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_NoAccountInformation_ReturnsNoAccountIds()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = LoadFixture("happy_path.csv");

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.AccountIds.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Account Information,Data,Account,U0000001 (Custom Consolidated)")]
    [InlineData("Account Information,Data,Account,u0000001")]
    [InlineData("account information,data, account ,U0000001")]
    public async Task ParseAsync_AccountCellVariant_ReturnsUppercaseId(string accountRow)
    {
        var result = await ParseWithAccountRowsAsync(accountRow);

        result.AccountIds.Should().Equal("U0000001");
    }

    [Fact]
    public async Task ParseAsync_CommaSeparatedAccountCell_ReturnsBothIds()
    {
        var result = await ParseWithAccountRowsAsync("Account Information,Data,Account,\"U0000001, U0000002\"");

        result.AccountIds.Should().Equal("U0000001", "U0000002");
    }

    [Fact]
    public async Task ParseAsync_TwoAccountRows_ReturnsBothIdsOnce()
    {
        var result = await ParseWithAccountRowsAsync(
            $"{ACCOUNT_ROW}\nAccount Information,Data,Account,U0000002\n{ACCOUNT_ROW}");

        result.AccountIds.Should().Equal("U0000001", "U0000002");
    }

    [Theory]
    [InlineData("U0000001, U0000002")]
    [InlineData("U0000001,U0000002,,")]
    [InlineData(",U0000001,,U0000002")]
    public async Task ParseAsync_AccountListSpilledOverCells_ReturnsBothIds(string accountCells)
    {
        var result = await ParseWithAccountRowsAsync($"Account Information,Data,Account,{accountCells}");

        result.AccountIds.Should().Equal("U0000001", "U0000002");
        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("U0000001,,  ,")]
    [InlineData("U0000001,(Custom Consolidated)")]
    [InlineData("U0000001 - Exxon / Maxx; Main")]
    public async Task ParseAsync_BlankOrPlainCellsAfterAccountId_ReportsNothingUnreadable(string accountCells)
    {
        var result = await ParseWithAccountRowsAsync($"Account Information,Data,Account,{accountCells}");

        result.AccountIds.Should().Equal("U0000001");
        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("U***0001")]
    [InlineData("U*****0001 (Custom Consolidated)")]
    public async Task ParseAsync_MaskedAccountCell_ReturnsCanonicalMaskedId(string accountCell)
    {
        var result = await ParseWithAccountRowsAsync($"Account Information,Data,Account,{accountCell}");

        result.AccountIds.Should().Equal("U***0001");
        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("U0000XXX")]
    [InlineData("U*0001")]
    [InlineData("U***01")]
    [InlineData("U******")]
    [InlineData("U 0000001")]
    [InlineData("U\u2022\u2022\u20220001")]
    [InlineData("Consolidated")]
    [InlineData("-")]
    public async Task ParseAsync_UnreadableAccountCell_ReturnsNoIdAndReportsUnreadable(string accountCell)
    {
        var result = await ParseWithAccountRowsAsync($"Account Information,Data,Account,{accountCell}");

        result.AccountIds.Should().BeEmpty();
        result.UnreadableAccountRows.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Account,")]
    [InlineData("Account,   ")]
    [InlineData("Account,, ,")]
    [InlineData("Account")]
    [InlineData("Accounts Included,")]
    [InlineData("Accounts Included")]
    public async Task ParseAsync_BlankOrTruncatedAccountRow_ReportsUnreadable(string fieldAndValue)
    {
        var result = await ParseWithAccountRowsAsync($"Account Information,Data,{fieldAndValue}");

        result.AccountIds.Should().BeEmpty();
        result.UnreadableAccountRows.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Account Information,Data,Name,U***01")]
    [InlineData("Account Information,Header,Account")]
    [InlineData("Account Information,Data")]
    public async Task ParseAsync_NoAccountRow_ReportsNothingUnreadable(string row)
    {
        var result = await ParseWithAccountRowsAsync(row);

        result.AccountIds.Should().BeEmpty();
        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("\"U0000001, U***01\"")]
    [InlineData("\"U******, U0000001\"")]
    [InlineData("U0000001 *")]
    [InlineData("U0000001 U\u2022\u2022\u2022")]
    [InlineData("U0000001 \u2022\u2022\u2022")]
    [InlineData("U0000001 UXXXXXXX")]
    [InlineData("U0000001 U-------")]
    [InlineData("U0000001 (du-------)")]
    [InlineData("U0000001 uxxx")]
    [InlineData("U0000001 U#######")]
    [InlineData("U0000001 \u0405mith")]
    [InlineData("U0000001, U***01")]
    [InlineData("U******,U0000001")]
    [InlineData("U0000001 \u0661\u0662")]
    [InlineData("U0000001\nAccount Information,Data,Account,Consolidated")]
    [InlineData("U0000001\nAccount Information,Data,Account,")]
    [InlineData("U0000001\nAccount Information,Data,Account")]
    [InlineData("U0000001\nAccount Information,Data,Accounts Included,")]
    [InlineData("U0000001\nAccount Information,Data,Accounts Included")]
    [InlineData("U***01\nAccount Information,Data,Account,U0000001")]
    public async Task ParseAsync_ReadableAccountBesideUnreadableOne_ReturnsIdAndReportsUnreadable(string accountCells)
    {
        var result = await ParseWithAccountRowsAsync($"Account Information,Data,Account,{accountCells}");

        result.AccountIds.Should().Equal("U0000001");
        result.UnreadableAccountRows.Should().ContainSingle();
    }

    [Fact]
    public async Task ParseAsync_UnreadableAccountInSecondAccountRow_ReturnsItsRowNumber()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            $"{ACCOUNT_ROW}\nAccount Information,Data,Account,U***01\nDividends,Header,Currency,Date,Description,Amount\n"));

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Value.UnreadableAccountRows.Should().Equal(2);
    }

    [Fact]
    public async Task ParseAsync_PlainWordsBesideAccountId_ReportsNothingUnreadable()
    {
        var result = await ParseWithAccountRowsAsync("Account Information,Data,Account,U0000001 (Custom Consolidated)");

        result.UnreadableAccountRows.Should().BeEmpty();
    }

    [Theory]
    [InlineData("U***0001", "0001")]
    [InlineData("U***73", "73")]
    public async Task ParseAsync_AccountCell_LeavesNoTraceInLogsOrErrors(string accountCell, string visibleDigits)
    {
        var log = new CapturingLogger<IbkrCsvParser>();
        IStatementParser parser = new IbkrCsvParser(log);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            $"Account Information,Data,Account,{accountCell}\nDividends,Header,Currency,Date,Description,Amount\n"));

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        log.Entries.Should().NotBeEmpty();
        string.Join('\n', log.Entries.Select(e => $"{e.Message} {e.Exception}")
                .Concat(result.Value.Errors.Select(e => e.ToString())))
            .Should().NotContain(visibleDigits);
    }

    [Theory]
    [InlineData(ACCOUNT_ROW)]
    [InlineData("Account Information,Data,Account,U***0001")]
    [InlineData("Account Information,Data,Account,U***01")]
    public async Task ParseAsync_AccountInformationFixture_IncomeMatchesStatementWithoutSection(string accountRow)
    {
        var result = await ParseWithAccountRowsAsync(accountRow);

        var date = new DateOnly(2024, 3, 1);
        result.Dividends.Should().Equal(
            new DividendRecord(date, "USD", "ACME", 100.00m, 10.00m),
            new DividendRecord(date, "USD", "ZETA", 33.33m, 5.00m));
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ParseAsync_OnlyAccountInformation_ReturnsInvalidFormat()
    {
        IStatementParser parser = new IbkrCsvParser(NullLogger<IbkrCsvParser>.Instance);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(ACCOUNT_ROW));

        var result = await parser.ParseAsync(stream, TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be("INVALID_FORMAT");
    }
}
