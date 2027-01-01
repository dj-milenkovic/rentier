using FluentAssertions;
using NSubstitute;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>The import banner shows localised text for known failures, never the handler's own message.</summary>
public class ReportsViewModelImportErrorTests
{
    private const string HANDLER_MESSAGE = "ZZMARKER289 raw";

    private static ReportsViewModel CreateVm(string errorCode, string culture)
    {
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
        var importReport = Substitute.For<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        importReport.HandleAsync(Arg.Any<ImportReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Failure(new Error(errorCode, HANDLER_MESSAGE)));
        var localization = new LocalizationService();
        localization.SetCulture(culture);

        return new ReportsViewModel(
            new ReportsHandlers(
                getReports,
                importReport,
                Substitute.For<ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>>(),
                Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>()),
            DesktopTestDoubles.Confirmation(),
            DesktopTestDoubles.ImportDialog(new ReportImportSelection(Guid.NewGuid(), "bad.csv", [1, 2, 3])),
            DesktopTestDoubles.FileSave(),
            Substitute.For<INavigationService>(),
            ImmediateSequencer.Instance,
            localization);
    }

    private static async Task<string?> ImportErrorAsync(string errorCode, string culture = "en")
    {
        var vm = CreateVm(errorCode, culture);
        await vm.ImportCommand.RunAsync();
        return vm.ErrorMessage;
    }

    [Fact]
    public async Task ImportCommand_InvalidCsv_ShowsLocalizedInvalidCsvError()
    {
        var message = await ImportErrorAsync(ErrorCodes.REPORT_IMPORT_INVALID_CSV);

        message.Should().Be(
            "This file could not be read as an IBKR Activity Statement. Check that the statement was exported as CSV.");
    }

    [Fact]
    public async Task ImportCommand_InvalidCsvInSerbian_ShowsSerbianError()
    {
        var message = await ImportErrorAsync(ErrorCodes.REPORT_IMPORT_INVALID_CSV, "sr-Latn");

        message.Should().Be(
            "Ovu datoteku nije moguće pročitati kao IBKR Activity Statement. Proverite da li je izvod izvezen u CSV formatu.");
    }

    [Fact]
    public async Task ImportCommand_InvalidCsv_DoesNotShowHandlerMessage()
    {
        var message = await ImportErrorAsync(ErrorCodes.REPORT_IMPORT_INVALID_CSV);

        message.Should().NotContain("ZZMARKER289");
    }

    [Theory]
    [InlineData("en", "Rentier saved this statement but created no filings: it names an IBKR account that is not among this importer's expected accounts, or one that Rentier cannot read. If the account is yours and only missing from the list, add it in Settings → Importers, then delete this report and import the file again. If an account cannot be read, delete this report and export the statement again.")]
    [InlineData("sr-Latn", "Rentier je sačuvao ovaj izvod, ali nije napravio prijave: izvod navodi IBKR račun koji nije među očekivanim računima ovog uvoznika ili račun koji Rentier ne može da pročita. Ako je račun vaš i samo nedostaje na listi, dodajte ga u Podešavanja → Uvoznici, zatim obrišite ovaj izveštaj i ponovo uvezite datoteku. Ako račun ne može da se pročita, obrišite ovaj izveštaj i ponovo izvezite izvod.")]
    public async Task ImportCommand_AccountMismatch_ShowsLocalizedMismatchError(string culture, string expected)
    {
        var message = await ImportErrorAsync(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISMATCH, culture);

        message.Should().Be(expected);
    }

    [Theory]
    [InlineData("en", "Rentier saved this statement but created no filings: it names no IBKR account that Rentier can read, and this importer expects one. Export the statement again with its Account Information section, delete this report and import the new file. Clearing the expected accounts in Settings → Importers also works, but it turns the check off for all later imports of this importer.")]
    [InlineData("sr-Latn", "Rentier je sačuvao ovaj izvod, ali nije napravio prijave: izvod ne navodi IBKR račun koji Rentier može da pročita, a ovaj uvoznik ga očekuje. Ponovo izvezite izvod sa sekcijom Account Information, obrišite ovaj izveštaj i uvezite novu datoteku. Možete i da uklonite očekivane račune u Podešavanja → Uvoznici, ali to isključuje proveru za sve kasnije uvoze ovog uvoznika.")]
    public async Task ImportCommand_AccountMissing_ShowsLocalizedMissingError(string culture, string expected)
    {
        var message = await ImportErrorAsync(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISSING, culture);

        message.Should().Be(expected);
    }

    [Theory]
    [InlineData("en", "Rentier saved this statement but did not process it: this importer has no taxpayer profile, so no filings were created. Choose a profile in Settings → Importers, then delete this report and import the file again.")]
    [InlineData("sr-Latn", "Rentier je sačuvao ovaj izvod, ali ga nije obradio: ovaj uvoznik nema profil poreskog obveznika, pa nijedna prijava nije kreirana. Izaberite profil u Podešavanja → Uvoznici, zatim obrišite ovaj izveštaj i ponovo uvezite datoteku.")]
    public async Task ImportCommand_NoTaxpayerProfile_ShowsLocalizedProfileError(string culture, string expected)
    {
        var message = await ImportErrorAsync(ErrorCodes.REPORT_PROCESS_NO_TAXPAYER, culture);

        message.Should().Be(expected);
    }

    [Theory]
    [InlineData(ErrorCodes.REPORT_PROCESS_NO_ATTACHMENT, "en", "Rentier saved this statement but could not process it, so no filings were created. Check the importer in Settings → Importers, then delete this report and import the file again.")]
    [InlineData(ErrorCodes.REPORT_PROCESS_NO_ATTACHMENT, "sr-Latn", "Rentier je sačuvao ovaj izvod, ali nije mogao da ga obradi, pa nijedna prijava nije kreirana. Proverite uvoznika u Podešavanja → Uvoznici, zatim obrišite ovaj izveštaj i ponovo uvezite datoteku.")]
    [InlineData(ErrorCodes.IMPORTER_NOT_FOUND, "en", "Rentier saved this statement but could not process it, so no filings were created. Check the importer in Settings → Importers, then delete this report and import the file again.")]
    [InlineData(ErrorCodes.IMPORTER_NOT_FOUND, "sr-Latn", "Rentier je sačuvao ovaj izvod, ali nije mogao da ga obradi, pa nijedna prijava nije kreirana. Proverite uvoznika u Podešavanja → Uvoznici, zatim obrišite ovaj izveštaj i ponovo uvezite datoteku.")]
    [InlineData(ErrorCodes.REPORT_PROCESS_PARSE_FAILED, "en", "Rentier saved this statement but could not process it, so no filings were created. Check the importer in Settings → Importers, then delete this report and import the file again.")]
    [InlineData(ErrorCodes.REPORT_PROCESS_PARSE_FAILED, "sr-Latn", "Rentier je sačuvao ovaj izvod, ali nije mogao da ga obradi, pa nijedna prijava nije kreirana. Proverite uvoznika u Podešavanja → Uvoznici, zatim obrišite ovaj izveštaj i ponovo uvezite datoteku.")]
    public async Task ImportCommand_OtherRejection_ShowsLocalizedGenericError(string errorCode, string culture, string expected)
    {
        var message = await ImportErrorAsync(errorCode, culture);

        message.Should().Be(expected);
    }

    [Theory]
    [InlineData("en", "Rentier saved this statement, but no income row in it could be processed, so no filings were created. Check the file and your existing filings, then enter or correct the income manually if needed.")]
    [InlineData("sr-Latn", "Rentier je sačuvao ovaj izvod, ali nijedan red sa prihodom nije mogao da se obradi, pa nijedna prijava nije kreirana. Proverite datoteku i postojeće prijave, pa po potrebi ručno unesite ili ispravite prihod.")]
    public async Task ImportCommand_NoIncomeProcessed_ShowsLocalizedError(string culture, string expected)
    {
        var message = await ImportErrorAsync("REPORT_PROCESS_NO_INCOME_PROCESSED", culture);

        message.Should().Be(expected);
    }

    [Theory]
    [InlineData(ErrorCodes.REPORT_IMPORT_FAILED)]
    [InlineData(ErrorCodes.REPORT_IMPORT_DUPLICATE)]
    [InlineData(ErrorCodes.REPORT_PROCESS_DEFERRED)]
    [InlineData(ErrorCodes.REPORT_PROCESS_ATTEMPTS_EXHAUSTED)]
    public async Task ImportCommand_FailureThatIsNotARejection_KeepsHandlerMessage(string errorCode)
    {
        var message = await ImportErrorAsync(errorCode, "sr-Latn");

        message.Should().Be(HANDLER_MESSAGE);
    }

    [Fact]
    public async Task ImportCommand_AccountMismatch_DoesNotShowHandlerMessage()
    {
        var message = await ImportErrorAsync(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISMATCH);

        message.Should().NotContain("ZZMARKER289");
    }
}
