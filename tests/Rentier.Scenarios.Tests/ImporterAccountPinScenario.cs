using System.Text;
using FluentAssertions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.Scenarios.Tests;

/// <summary>
/// Issue #254: manual import through the real parser, handlers and SQLite for an importer that
/// expects particular IBKR accounts. The statement is synthetic. Its Account row layout and masked
/// ids are confirmed for single-account statements only; the consolidated layout is not.
/// </summary>
/// <remarks>
/// Hand-computed for 108.50 RSD/USD, income on 2024-03-01:
///   ACME gross = Round(100.00 × 108.50, 2) = 10850.00; withheld = Round(10.00 × 108.50, 2) = 1085.00
///   ACME tax   = Round(10850.00 × 0.15, 2) =  1627.50; to pay   = 1627.50 − 1085.00        =  542.50
///   ZETA gross = Round(33.33 × 108.50, 2)  = Round(3616.305, 2) = 3616.31 (midpoint away from zero)
///   ZETA held  = Round(5.00 × 108.50, 2)   =   542.50
///   ZETA tax   = Round(3616.31 × 0.15, 2)  = Round(542.4465, 2) =  542.45
///   ZETA to pay = max(542.45 − 542.50, 0)  =     0.00
///   Deadline: Friday 2024-03-01 + 30 days = Sunday 2024-03-31 → Monday 2024-04-01
/// </remarks>
[Trait("Category", "Integration")]
public sealed class ImporterAccountPinScenario : IAsyncLifetime
{
    private const string STATEMENT_NAME = "statement.csv";
    private const string STATEMENT_ACCOUNT = "U0000001";
    private const string OTHER_ACCOUNT = "U0000002";
    private const string ACCOUNT_ROW = "Account Information,Data,Account,U0000001\n";

    private const string STATEMENT =
        "Statement,Header,Field Name,Field Value\n" +
        "Statement,Data,Title,Activity Statement\n" +
        "Account Information,Header,Field Name,Field Value\n" +
        "Account Information,Data,Name,Test Person\n" +
        ACCOUNT_ROW +
        "Account Information,Data,Account Alias,Savings\n" +
        "Account Information,Data,Base Currency,USD\n" +
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        "Dividends,Data,USD,2024-03-01,\"ACME(US0000000001) Cash Dividend USD 1.00 per Share\",100.00\n" +
        "Dividends,Data,USD,2024-03-01,\"ZETA(US0000000002) Cash Dividend USD 0.3333 per Share\",33.33\n" +
        "Dividends,Data,Total,,,133.33\n" +
        "Withholding Tax,Header,Currency,Date,Description,Amount,Code\n" +
        "Withholding Tax,Data,USD,2024-03-01,\"ACME(US0000000001) Cash Dividend USD 1.00 per Share - US Tax\",-10.00,\n" +
        "Withholding Tax,Data,USD,2024-03-01,\"ZETA(US0000000002) Cash Dividend USD 0.3333 per Share - US Tax\",-5.00,\n" +
        "Withholding Tax,Data,Total,,,-15.00,\n";

    /// <summary>
    /// A masked Account value followed by the other rows a full section is expected to carry. Only the
    /// Account row is confirmed from a real statement; the extra rows are synthetic.
    /// </summary>
    private const string SYNTHETIC_FULL_SECTION =
        "U***0001\n" +
        "Account Information,Data,Account Type,Individual\n" +
        "Account Information,Data,Customer Type,Individual\n" +
        "Account Information,Data,Account Capabilities,Margin";

    private readonly ScenarioFixture _fixture = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _fixture.Get<IExchangeRateCacheRepository>()
            .SaveAsync(new ExchangeRate(new DateOnly(2024, 3, 1), "USD", 108.50m), CancellationToken.None);
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Theory]
    [InlineData("A", "", "U0000001")]
    [InlineData("B", "U0000001", "U0000001")]
    [InlineData("C", " u0000001 ", "U0000001")]
    [InlineData("G", "U0000001; U0000002", "U0000001")]
    [InlineData("H", "U0000001", "U0000001 (Custom Consolidated)")]
    [InlineData("J", "", null)]
    [InlineData("K", "", "U0000002")]
    [InlineData("full pin, masked statement", "U0000001", "U***0001")]
    [InlineData("masked pin, masked statement", "U***0001", "U***0001")]
    [InlineData("masked pin, full statement", "U***0001", "U0000001")]
    [InlineData("no pin, unreadable statement", "", "U***01")]
    [InlineData("full pin, full synthetic section", "U0000001", SYNTHETIC_FULL_SECTION)]
    [InlineData("masked pin, full synthetic section", "U***0001", SYNTHETIC_FULL_SECTION)]
    [InlineData("alias shaped like another id", "U0000001", "U0000001\nAccount Information,Data,Account Alias,U0000009")]
    [InlineData("readable expected list", "U0000001; U0000002", "U0000001\nAccount Information,Data,Accounts Included,\"U0000001, U0000002\"")]
    [InlineData("no pin, truncated rows", "", "U0000001\nAccount Information,Data,Accounts Included\nAccount Information,Data,Account,")]
    public async Task PinnedImport_StatementForPinnedAccount_CreatesHandComputedFilings(
        string caseId, string expectedAccounts, string? accountCell)
    {
        var importerId = await AddImporterAsync(expectedAccounts);

        await ImportAsync(importerId, accountCell);

        (await AllFilingsAsync()).OrderBy(f => f.PayingEntity, StringComparer.Ordinal)
            .Select(f => (f.PayingEntity, f.GrossIncomeRsd, f.WhtPaidRsd, f.GrossTaxPayableRsd, f.TaxPayableRsd, f.FilingDeadline))
            .Should().Equal(
                [
                    ("ACME", 10850.00m, 1085.00m, 1627.50m, 542.50m, new DateOnly(2024, 4, 1)),
                    ("ZETA", 3616.31m, 542.50m, 542.45m, 0.00m, new DateOnly(2024, 4, 1)),
                ],
                because: "case {0} must match the worked example", caseId);
    }

    [Theory]
    [InlineData("D", OTHER_ACCOUNT, "U0000001", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("E", STATEMENT_ACCOUNT, null, "REPORT_PROCESS_ACCOUNT_MISSING")]
    [InlineData("F", STATEMENT_ACCOUNT, "\"U0000001, U0000002\"", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("F, second row", STATEMENT_ACCOUNT, "U0000001\nAccount Information,Data,Account,U0000002", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("F, unquoted list", STATEMENT_ACCOUNT, "U0000001, U0000002", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("unquoted list with unreadable", STATEMENT_ACCOUNT, "U0000001, U***01", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("Accounts Included row", STATEMENT_ACCOUNT, "U0000001\nAccount Information,Data,Accounts Included,\"U0000001, U0000002\"", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("space after section", STATEMENT_ACCOUNT, "U0000001\nAccount Information ,Data,Account,U0000002", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("space before row type", STATEMENT_ACCOUNT, "U0000001\nAccount Information, Data,Account,U0000002", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("beside blank account row", STATEMENT_ACCOUNT, "U0000001\nAccount Information,Data,Account,", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("beside truncated account row", STATEMENT_ACCOUNT, "U0000001\nAccount Information,Data,Account", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("beside blank list", STATEMENT_ACCOUNT, "U0000001\nAccount Information,Data,Accounts Included,", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("beside truncated list", STATEMENT_ACCOUNT, "U0000001\nAccount Information,Data,Accounts Included", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("single asterisk", STATEMENT_ACCOUNT, "U*0001", "REPORT_PROCESS_ACCOUNT_MISSING")]
    [InlineData("beside bullets", STATEMENT_ACCOUNT, "\"U0000001, U\u2022\u2022\u2022\"", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("beside X mask", STATEMENT_ACCOUNT, "\"U0000001, UXXXXXXX\"", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("same last digits, both full", STATEMENT_ACCOUNT, "U1110001", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("other masked digits", STATEMENT_ACCOUNT, "U***0002", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("other masked prefix F", STATEMENT_ACCOUNT, "F***0001", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("other masked prefix DU", STATEMENT_ACCOUNT, "DU***0001", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("extra masked account", STATEMENT_ACCOUNT, "\"U***0001, U***0002\"", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("masked beside two digits", STATEMENT_ACCOUNT, "\"U***0001, U***01\"", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("masked beside no digits", STATEMENT_ACCOUNT, "U***0001\nAccount Information,Data,Account,U******", "REPORT_PROCESS_ACCOUNT_MISMATCH")]
    [InlineData("only two digits", STATEMENT_ACCOUNT, "U***01", "REPORT_PROCESS_ACCOUNT_MISSING")]
    [InlineData("only no digits", STATEMENT_ACCOUNT, "U******", "REPORT_PROCESS_ACCOUNT_MISSING")]
    [InlineData("blank", STATEMENT_ACCOUNT, "", "REPORT_PROCESS_ACCOUNT_MISSING")]
    public async Task PinnedImport_StatementNotForPinnedAccount_IsRejectedWithoutFilings(
        string caseId, string expectedAccounts, string? accountCell, string expectedCode)
    {
        var importerId = await AddImporterAsync(expectedAccounts);

        var result = await ImportAsync(importerId, accountCell);

        result.IsSuccess.Should().BeFalse(because: "case {0} must be rejected", caseId);
        result.Error.Code.Should().Be(expectedCode);
        (await AllFilingsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task PinnedImport_OnlyAliasMatchesPin_IsRejectedWithoutFilings()
    {
        var importerId = await AddImporterAsync(STATEMENT_ACCOUNT);
        var statement = STATEMENT.Replace(ACCOUNT_ROW, string.Empty).Replace("Account Alias,Savings", "Account Alias,U0000001");

        var result = await ImportStatementAsync(importerId, statement);

        result.Error.Code.Should().Be("REPORT_PROCESS_ACCOUNT_MISSING");
        (await AllFilingsAsync()).Should().BeEmpty();
    }

    /// <summary>
    /// Both income rows carry an unreadable amount, so nothing can be filed although the account matches.
    /// </summary>
    [Fact]
    public async Task Import_EveryIncomeRowFails_ReturnsFailureAndStoresReportAsError()
    {
        var importerId = await AddImporterAsync(STATEMENT_ACCOUNT);
        var statement = STATEMENT.Replace(",100.00\n", ",ZZBAD\n").Replace(",33.33\n", ",ZZBAD\n");

        var result = await ImportStatementAsync(importerId, statement);

        result.Error.Code.Should().Be("REPORT_PROCESS_NO_INCOME_PROCESSED");
        result.Error.Message.Should().NotContain("ZZBAD");
        (await SingleReportAsync()).Status.Should().Be(ReportStatus.Error);
        (await AllFilingsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task PinnedImport_StatementForOtherAccount_StoresReportAsError()
    {
        var importerId = await AddImporterAsync(OTHER_ACCOUNT);

        await ImportAsync(importerId, STATEMENT_ACCOUNT);

        (await SingleReportAsync()).Status.Should().Be(ReportStatus.Error);
    }

    [Fact]
    public async Task PinnedImport_StatementForOtherAccount_StoresIdFreeReason()
    {
        var importerId = await AddImporterAsync(OTHER_ACCOUNT);

        var result = await ImportAsync(importerId, STATEMENT_ACCOUNT);

        (await SingleReportAsync()).LastProcessingError.Should().NotBeNullOrEmpty()
            .And.NotContainAny(STATEMENT_ACCOUNT, OTHER_ACCOUNT);
        result.Error.Message.Should().NotContainAny(STATEMENT_ACCOUNT, OTHER_ACCOUNT);
    }

    [Fact]
    public async Task PinnedImport_MaskedStatementForOtherAccount_StoresReasonWithoutVisibleDigits()
    {
        var importerId = await AddImporterAsync(OTHER_ACCOUNT);

        var result = await ImportAsync(importerId, "U***0001");

        (await SingleReportAsync()).LastProcessingError.Should().NotBeNullOrEmpty().And.NotContainAny("0001", "0002");
        result.Error.Message.Should().NotContainAny("0001", "0002");
    }

    [Fact]
    public async Task RecoveryAfterFixingPin_DeleteAndReimport_CreatesFilings()
    {
        var importerId = await AddImporterAsync(OTHER_ACCOUNT);
        await ImportAsync(importerId, STATEMENT_ACCOUNT);
        var importer = (await _fixture.Get<IImporterRepository>().GetByIdAsync(importerId, Ct))!;
        await SendAsync<UpdateImporterCommand, VoidResult>(new UpdateImporterCommand(
            importerId, importer.DisplayName, importer.ReportType, importer.TaxpayerProfileId, null,
            string.Empty, string.Empty, string.Empty, string.Empty, STATEMENT_ACCOUNT));
        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand((await SingleReportAsync()).Id));

        var reimport = await ImportAsync(importerId, STATEMENT_ACCOUNT);

        reimport.IsSuccess.Should().BeTrue();
        (await SingleReportAsync()).Status.Should().Be(ReportStatus.Processed);
        (await AllFilingsAsync()).Should().HaveCount(2);
    }

    /// <summary>Imports the statement with this Account cell, or without an Account row when null.</summary>
    private Task<Result<Guid, Error>> ImportAsync(Guid importerId, string? accountCell)
    {
        var accountRow = accountCell is null ? string.Empty : $"Account Information,Data,Account,{accountCell}\n";
        return ImportStatementAsync(importerId, STATEMENT.Replace(ACCOUNT_ROW, accountRow));
    }

    private Task<Result<Guid, Error>> ImportStatementAsync(Guid importerId, string statement)
        => _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>()
            .HandleAsync(new ImportReportCommand(importerId, STATEMENT_NAME, Encoding.UTF8.GetBytes(statement)), Ct);

    private async Task<TValue> SendAsync<TCommand, TValue>(TCommand command)
    {
        var result = await _fixture.Get<ICommandHandler<TCommand, Result<TValue, Error>>>().HandleAsync(command, Ct);
        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        return result.Value;
    }

    private async Task<Guid> AddImporterAsync(string expectedAccounts)
    {
        await SendAsync<SaveTaxpayerProfileCommand, VoidResult>(
            new SaveTaxpayerProfileCommand("1234567890123", "Test Person", "Test Address 1", "049"));
        var profileId = (await _fixture.Get<ITaxpayerProfileRepository>().GetAsync(Ct))!.Id;
        return await SendAsync<AddImporterCommand, Guid>(new AddImporterCommand(
            "IBKR Test", ReportType.IbkrCsv, profileId, null,
            string.Empty, string.Empty, string.Empty, string.Empty, expectedAccounts));
    }

    private Task<IReadOnlyList<Filing>> AllFilingsAsync() => _fixture.Get<IFilingRepository>().GetAllAsync(Ct);

    private async Task<Report> SingleReportAsync()
    {
        var (items, _) = await _fixture.Get<IReportRepository>().GetPagedAsync(null, 0, 10, sortDescending: true, Ct);
        var id = items.Should().ContainSingle().Subject.Id;
        return (await _fixture.Get<IReportRepository>().GetByIdAsync(id, Ct))!;
    }
}
