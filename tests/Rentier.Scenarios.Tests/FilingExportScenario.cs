using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Xunit;

namespace Rentier.Scenarios.Tests;

/// <summary>
/// Issue #274: export through the real handlers, serializer and SQLite when stored text holds a
/// character XML 1.0 cannot carry, and the remedies the Filings page tells the user to follow.
/// Hand-computed for rate = 117.5432 RSD/USD, dividend 24.00 USD with 3.60 USD withheld:
///   gross      = Round(24.00 × 117.5432, 2) = Round(2821.0368, 2)  = 2821.04
///   withheld   = Round( 3.60 × 117.5432, 2) = Round(423.15552, 2)  =  423.16
///   gross tax  = Round(2821.04 × 0.15, 2)   = Round(423.156, 2)    =  423.16
///   to pay     = max(423.16 − 423.16, 0)                           =    0.00
/// </summary>
[Trait("Category", "Integration")]
public sealed class FilingExportScenario : IAsyncLifetime
{
    private const string STATEMENT_NAME = "statement_2024.csv";
    private const string BAD_NOTES = "Isplata\u000Bdividende";
    private const string CORRECTED_NOTES = "Isplata dividende";

    private static readonly DateOnly IncomeDate = new(2024, 1, 15);
    private static readonly XNamespace Ns1 = "http://pid.purs.gov.rs";

    private static readonly byte[] StatementCsv = Encoding.UTF8.GetBytes(
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        "Dividends,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend USD 0.24 per Share\",24.00\n" +
        "Withholding Tax,Header,Currency,Date,Description,Amount\n" +
        "Withholding Tax,Data,USD,2024-01-15,\"AAPL(US0378331005) Cash Dividend USD 0.24 per Share - US Tax\",-3.60\n");

    private static readonly byte[] SecondStatementCsv = Encoding.UTF8.GetBytes(
        "Dividends,Header,Currency,Date,Description,Amount\n" +
        "Dividends,Data,USD,2024-01-15,\"MSFT(US5949181045) Cash Dividend USD 0.12 per Share\",12.00\n");

    private readonly ScenarioFixture _fixture = new();

    public async ValueTask InitializeAsync()
    {
        await _fixture.InitializeAsync();
        await _fixture.Get<IExchangeRateCacheRepository>()
            .SaveAsync(new ExchangeRate(IncomeDate, "USD", 117.5432m), CancellationToken.None);
    }

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task ExportFiling_ProfileNameWithControlCharacter_ReturnsInvalidCharacterFailure()
    {
        var profileId = await StoreLegacyProfileAsync("Petar\u000BPetrović");
        var filingId = await AddStoredFilingAsync(profileId);

        var export = await ExportAsync(filingId);

        export.IsSuccess.Should().BeFalse();
        export.Error.Code.Should().Be(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_FULL_NAME);
    }

    [Fact]
    public async Task ExportFiling_ProfileNameRetyped_ExportsRetypedName()
    {
        var profileId = await StoreLegacyProfileAsync("Petar\u000BPetrović");
        var filingId = await AddStoredFilingAsync(profileId);
        await SaveProfileAsync("Petar Petrović");

        var export = await ExportAsync(filingId);

        ExportedValues(export, "ImePrezimeObveznika").Should().Equal(" Petar Petrović ");
    }

    [Fact]
    public async Task ExportFiling_ImporterNotesCorrectedOnly_StillFailsBecauseFilingKeepsItsSnapshot()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var importerId = await StoreLegacyImporterAsync(profileId, BAD_NOTES);
        await ImportStatementAsync(importerId);
        await CorrectImporterNotesAsync(importerId, profileId);

        var export = await ExportAsync((await SingleFilingAsync()).Id);

        export.IsSuccess.Should().BeFalse();
        export.Error.Code.Should().Be(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES);
    }

    [Fact]
    public async Task DeleteReport_StatementWithInvalidNotes_DeletesItsFilings()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var importerId = await StoreLegacyImporterAsync(profileId, BAD_NOTES);
        var reportId = await ImportStatementAsync(importerId);

        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(reportId));

        (await AllFilingsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ExportFiling_StatementDeletedAndReimportedWithCorrectedNotes_ExportsCorrectedNotesAndSameAmounts()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var importerId = await StoreLegacyImporterAsync(profileId, BAD_NOTES);
        var reportId = await ImportStatementAsync(importerId);
        await CorrectImporterNotesAsync(importerId, profileId);
        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(reportId));
        await ImportStatementAsync(importerId);

        var export = await ExportAsync((await SingleFilingAsync()).Id);

        ExportedValues(export, "Ostalo").Should().Equal(CORRECTED_NOTES);
        AssertHandComputedAmounts(export);
    }

    [Fact]
    public async Task CreateManualFiling_NotesWithControlCharacter_IsRefusedAndNothingIsStored()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");

        var result = await _fixture.Get<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>()
            .HandleAsync(ManualEntry(profileId, BAD_NOTES), TestContext.Current.CancellationToken);

        result.Error.Code.Should().Be(ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES);
        (await AllFilingsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ImportStatement_StoredImporterNotesInvalid_StillCreatesFilingWithSameAmounts()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var importerId = await StoreLegacyImporterAsync(profileId, BAD_NOTES);

        await ImportStatementAsync(importerId);

        var filing = await SingleFilingAsync();
        filing.Should().BeEquivalentTo(new
        {
            Status = FilingStatus.Init,
            PaymentNotes = BAD_NOTES,
            GrossIncomeRsd = 2821.04m,
            WhtPaidRsd = 423.16m,
            GrossTaxPayableRsd = 423.16m,
            TaxPayableRsd = 0.00m,
            FilingDeadline = new DateOnly(2024, 2, 14),
        });
    }

    [Fact]
    public async Task ImportReport_DownloadedStatementReimportedAfterDelete_RecreatesFilingAsInitWithSameAmounts()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var importerId = await AddImporterAsync(profileId, CORRECTED_NOTES);
        var reportId = await ImportStatementAsync(importerId);
        await SendAsync<UpdateFilingStatusCommand, VoidResult>(
            new UpdateFilingStatusCommand((await SingleFilingAsync()).Id, FilingStatus.Filed));
        var attachment = await DownloadAsync(reportId);
        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(reportId));
        await ReimportAsync(importerId, attachment);

        var filing = await SingleFilingAsync();
        var export = await ExportAsync(filing.Id);

        filing.Status.Should().Be(FilingStatus.Init);
        AssertHandComputedAmounts(export);
    }

    [Fact]
    public async Task ImportReport_TwoStatementsSameImportDate_SecondReimportWithSameSuggestedNameIsRefused()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var importerId = await AddImporterAsync(profileId, CORRECTED_NOTES);
        var firstId = await ImportStatementAsync(importerId);
        var secondId = await SendAsync<ImportReportCommand, Guid>(
            new ImportReportCommand(importerId, "second_2024.csv", SecondStatementCsv));
        var first = await DownloadAsync(firstId);
        var second = await DownloadAsync(secondId);
        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(firstId));
        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(secondId));
        await ReimportAsync(importerId, first);

        var refused = await TryReimportAsync(importerId, second.SuggestedFileName, second.Content);

        second.SuggestedFileName.Should().Be(first.SuggestedFileName);
        refused.IsSuccess.Should().BeFalse();
        refused.Error.Code.Should().Be(ErrorCodes.REPORT_IMPORT_DUPLICATE);
    }

    [Fact]
    public async Task ImportReport_TwoStatementsSameImportDate_SecondReimportWithRenamedFileRestoresBothFilings()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var importerId = await AddImporterAsync(profileId, CORRECTED_NOTES);
        var firstId = await ImportStatementAsync(importerId);
        var secondId = await SendAsync<ImportReportCommand, Guid>(
            new ImportReportCommand(importerId, "second_2024.csv", SecondStatementCsv));
        var first = await DownloadAsync(firstId);
        var second = await DownloadAsync(secondId);
        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(firstId));
        await SendAsync<DeleteReportCommand, VoidResult>(new DeleteReportCommand(secondId));
        await ReimportAsync(importerId, first);

        await SendAsync<ImportReportCommand, Guid>(
            new ImportReportCommand(importerId, "renamed_" + second.SuggestedFileName, second.Content));

        (await AllFilingsAsync()).Should().HaveCount(2);
    }

    /// <summary>
    /// AAPL dividend 24.00 USD with 2.40 USD withheld on 2024-01-15 at 117.5432 RSD/USD:
    ///   gross      = Round(24.00 × 117.5432, 2) = Round(2821.0368, 2)  = 2821.04
    ///   withheld   = Round( 2.40 × 117.5432, 2) = Round(282.10368, 2)  =  282.10
    ///   gross tax  = Round(2821.04 × 0.15, 2)   = Round(423.156, 2)    =  423.16
    ///   to pay     = 423.16 − 282.10                                   =  141.06
    ///   deadline   = 2024-01-15 + 30 days                              = 2024-02-14 (Wednesday)
    /// </summary>
    [Fact]
    public async Task EditNotes_FiledFilingWithInvalidNotes_ExportEqualsTwinCreatedWithCorrectNotes()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var twinId = await SendAsync<CreateManualFilingCommand, Guid>(
            ManualEntry(profileId, CORRECTED_NOTES) with { NetReceived = 21.60m });
        var filingId = await AddStoredFilingAsync(
            profileId, whtPaidRsd: 282.10m, taxPayableRsd: 141.06m, BAD_NOTES, FilingStatus.Filed);
        var refused = await ExportAsync(filingId);

        await SendAsync<UpdateFilingPaymentNotesCommand, VoidResult>(
            new UpdateFilingPaymentNotesCommand(filingId, "  Isplata dividende "));

        var export = await ExportAsync(filingId);
        var twin = await ExportAsync(twinId);
        refused.Error.Code.Should().Be(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES);
        ExportedValues(export, "Ostalo").Should().Equal(CORRECTED_NOTES);
        ExportedValues(export, "PorezZaUplatu").Should().Equal("141.06", "141.06", "0.00");
        export.Value.Bytes.Should().Equal(twin.Value.Bytes);
        var repaired = (await AllFilingsAsync()).Single(f => f.Id == filingId);
        repaired.Status.Should().Be(FilingStatus.Filed);
        repaired.PaymentReference.Should().Be("97-123");
        (await TryEditNotesAsync(filingId, "Again")).Error.Code.Should().Be(ErrorCodes.FILING_NOTES_LOCKED);
    }

    [Fact]
    public async Task EditNotes_InitFiling_ChangesOnlyOstaloInExport()
    {
        var profileId = await SaveProfileAsync("Petar Petrović");
        var filingId = await SendAsync<CreateManualFilingCommand, Guid>(
            ManualEntry(profileId, "A") with { NetReceived = 21.60m });
        var first = await ExportAsync(filingId);
        var repeated = await ExportAsync(filingId);

        await SendAsync<UpdateFilingPaymentNotesCommand, VoidResult>(
            new UpdateFilingPaymentNotesCommand(filingId, "B"));

        var second = await ExportAsync(filingId);
        var firstText = Encoding.UTF8.GetString(first.Value.Bytes);
        repeated.Value.Bytes.Should().Equal(first.Value.Bytes);
        firstText.Should().Contain("<ns1:Ostalo>A</ns1:Ostalo>");
        second.Value.Bytes.Should().Equal(Encoding.UTF8.GetBytes(
            firstText.Replace("<ns1:Ostalo>A</ns1:Ostalo>", "<ns1:Ostalo>B</ns1:Ostalo>", StringComparison.Ordinal)));
    }

    private Task<Result<VoidResult, Error>> TryEditNotesAsync(Guid filingId, string notes) =>
        _fixture.Get<ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>>()
            .HandleAsync(new UpdateFilingPaymentNotesCommand(filingId, notes), TestContext.Current.CancellationToken);

    private async Task<ReportAttachmentDto> DownloadAsync(Guid reportId)
    {
        var result = await _fixture.Get<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>()
            .HandleAsync(new GetReportAttachmentQuery(reportId), TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        return result.Value;
    }

    private Task<Guid> ReimportAsync(Guid importerId, ReportAttachmentDto attachment) =>
        SendAsync<ImportReportCommand, Guid>(
            new ImportReportCommand(importerId, attachment.SuggestedFileName, attachment.Content));

    private Task<Result<Guid, Error>> TryReimportAsync(Guid importerId, string fileName, byte[] content) =>
        _fixture.Get<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>()
            .HandleAsync(new ImportReportCommand(importerId, fileName, content), TestContext.Current.CancellationToken);

    private static void AssertHandComputedAmounts(Result<ExportFilingResult, Error> export)
    {
        ExportedValues(export, "BrutoPrihod").Should().Equal("2821.04", "2821.04");
        ExportedValues(export, "PorezPlacenDrugojDrzavi").Should().Equal("423.16", "423.16");
        ExportedValues(export, "ObracunatiPorez").Should().Equal("423.16", "423.16");
        ExportedValues(export, "PorezZaUplatu").Should().OnlyContain(value => value == "0.00").And.HaveCount(3);
    }

    private static IEnumerable<string> ExportedValues(Result<ExportFilingResult, Error> export, string element)
    {
        export.IsSuccess.Should().BeTrue(because: export.IsSuccess ? string.Empty : export.Error.Message);
        using var stream = new MemoryStream(export.Value.Bytes);
        return XDocument.Load(stream).Descendants(Ns1 + element).Select(e => e.Value).ToList();
    }

    private async Task<TValue> SendAsync<TCommand, TValue>(TCommand command)
    {
        var result = await _fixture.Get<ICommandHandler<TCommand, Result<TValue, Error>>>()
            .HandleAsync(command, TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue(because: result.IsSuccess ? string.Empty : result.Error.Message);
        return result.Value;
    }

    private Task<Result<ExportFilingResult, Error>> ExportAsync(Guid filingId) =>
        _fixture.Get<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>()
            .HandleAsync(new ExportFilingCommand(filingId), TestContext.Current.CancellationToken);

    private async Task<Guid> SaveProfileAsync(string fullName)
    {
        await SendAsync<SaveTaxpayerProfileCommand, VoidResult>(
            new SaveTaxpayerProfileCommand("1234567890123", fullName, "Test Address 1", "049"));
        return (await _fixture.Get<ITaxpayerProfileRepository>().GetAsync(TestContext.Current.CancellationToken))!.Id;
    }

    private async Task<Guid> AddStoredFilingAsync(
        Guid profileId,
        decimal whtPaidRsd = 423.16m,
        decimal taxPayableRsd = 0.00m,
        string? notes = null,
        FilingStatus status = FilingStatus.Init)
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(
                incomeType: IncomeType.Dividend,
                payingEntity: "AAPL",
                incomeDate: IncomeDate,
                grossIncomeRsd: 2821.04m,
                whtPaidRsd: whtPaidRsd,
                grossTaxPayableRsd: 423.16m,
                taxPayableRsd: taxPayableRsd),
            taxpayerProfileId: profileId,
            filingDeadline: new DateOnly(2024, 2, 14),
            provenance: new FilingProvenance(PaymentNotes: notes));
        if (status == FilingStatus.Filed)
        {
            filing.AdvanceStatus(FilingStatus.Filed);
            filing.SetPaymentReference("97-123");
        }
        await _fixture.Get<IFilingRepository>().AddAsync(filing, TestContext.Current.CancellationToken);
        return filing.Id;
    }

    private Task<Guid> AddImporterAsync(Guid profileId, string notes) =>
        SendAsync<AddImporterCommand, Guid>(new AddImporterCommand(
            "IBKR Test", ReportType.IbkrCsv, profileId, null, string.Empty, string.Empty, string.Empty, notes, string.Empty));

    private Task<VoidResult> CorrectImporterNotesAsync(Guid importerId, Guid profileId) =>
        SendAsync<UpdateImporterCommand, VoidResult>(new UpdateImporterCommand(
            importerId, "IBKR Test", ReportType.IbkrCsv, profileId, null,
            string.Empty, string.Empty, string.Empty, CORRECTED_NOTES, string.Empty));

    private Task<Guid> ImportStatementAsync(Guid importerId) =>
        SendAsync<ImportReportCommand, Guid>(new ImportReportCommand(importerId, STATEMENT_NAME, StatementCsv));

    private static CreateManualFilingCommand ManualEntry(Guid profileId, string notes) =>
        new(profileId, IncomeType.Dividend, "AAPL", IncomeDate, "USD",
            GrossAmount: 24.00m, NetReceived: 20.40m, PaymentNotes: notes);

    private async Task<Guid> StoreLegacyProfileAsync(string fullName)
    {
        var profile = new TaxpayerProfile(Guid.NewGuid(), "1234567890123", fullName, "Test Address 1", "049");
        await _fixture.Get<ITaxpayerProfileRepository>().SaveAsync(profile, TestContext.Current.CancellationToken);
        return profile.Id;
    }

    private async Task<Guid> StoreLegacyImporterAsync(Guid profileId, string notes)
    {
        var importer = Importer.Create("IBKR Test", ReportType.IbkrCsv);
        importer.UpdateDetails(new ImporterDetails(
            "IBKR Test", ReportType.IbkrCsv, profileId, null, string.Empty, string.Empty, string.Empty, notes));
        await _fixture.Get<IImporterRepository>().AddAsync(importer, TestContext.Current.CancellationToken);
        return importer.Id;
    }

    private Task<IReadOnlyList<Filing>> AllFilingsAsync() =>
        _fixture.Get<IFilingRepository>().GetAllAsync(TestContext.Current.CancellationToken);

    private async Task<Filing> SingleFilingAsync() =>
        (await AllFilingsAsync()).Should().ContainSingle().Subject;
}
