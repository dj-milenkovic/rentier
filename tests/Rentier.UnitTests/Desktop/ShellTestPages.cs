using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using ReactiveUI;
using ReactiveUI.Primitives.Signals;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Composition;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Tests.Common.Fakes;

namespace Rentier.UnitTests;

/// <summary>
/// The shell's pages for <see cref="MainWindowViewModel"/> tests, constructed directly (no container)
/// over substitute handlers whose queries return empty results. A page that gains a constructor
/// dependency breaks the build here instead of failing a test at resolve time.
/// </summary>
internal static class ShellTestPages
{
    /// <summary>
    /// The real sidebar (built by <see cref="NavigationEntriesFactory"/>) over real pages, for tests
    /// that exercise navigation between them. <paramref name="navigation"/> is the service the pages
    /// raise jumps through; pass the same instance to the shell as its request source.
    /// </summary>
    public static ShellNavigation Navigation(ILocalizationService localization, INavigationService navigation) =>
        new(
            new NavigationEntriesFactory(localization, MainPages(navigation), SettingsPages()).Create(),
            () => ManualFiling(navigation));

    /// <summary>
    /// A one-page sidebar for tests that only exercise the shell itself (update bar, version text).
    /// </summary>
    public static ShellNavigation Stub() =>
        new([new NavigationEntry("Stub", new StubPage())], () => ManualFiling(new NavigationService()));

    /// <summary>A localization service that returns English sidebar labels.</summary>
    public static ILocalizationService Localization()
    {
        var localization = Substitute.For<ILocalizationService>();
        localization.CultureChanged.Returns(Signal.Never<string>());
        localization["Nav_Dashboard"].Returns("Dashboard");
        localization["Nav_Filings"].Returns("Filings");
        localization["Nav_Reports"].Returns("Reports");
        localization["Nav_Sync"].Returns("Sync");
        localization["Nav_Settings"].Returns("Settings");
        localization["Nav_Settings_Profile"].Returns("Profile");
        localization["Nav_Settings_Holidays"].Returns("Holidays");
        localization["Nav_Settings_Mailboxes"].Returns("Mailboxes");
        localization["Nav_Settings_Importers"].Returns("Importers");
        localization["Nav_Settings_Appearance"].Returns("Appearance");
        localization["Nav_Settings_Diagnostics"].Returns("Diagnostics");
        localization["Nav_Settings_WhatsNew"].Returns("What's new");
        return localization;
    }

    public static MainPages MainPages(INavigationService navigation) =>
        new(
            new DashboardViewModel(GetDashboard(), navigation),
            new FilingsViewModel(
                FilingsHandlers(), DesktopTestDoubles.Confirmation(), DesktopTestDoubles.FileSave(), navigation),
            new ReportsViewModel(
                ReportsHandlers(), DesktopTestDoubles.Confirmation(), DesktopTestDoubles.ImportDialog(),
                DesktopTestDoubles.FileSave(), navigation),
            new SyncViewModel(Substitute.For<ISyncAllCommandHandler>(), TestClock.Provider()));

    public static SettingsPages SettingsPages() =>
        new(
            new ProfileSettingsViewModel(
                Substitute.For<ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>>(),
                GetProfile()),
            new HolidaySettingsViewModel(
                Substitute.For<IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>>(),
                Substitute.For<ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<FetchHolidaysFromWebCommand, Result<IReadOnlyList<HolidayEntryDto>, Error>>>()),
            new MailboxSettingsViewModel(
                Substitute.For<IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>>(),
                Substitute.For<ICommandHandler<AddMailboxCommand, Result<Guid, Error>>>(),
                Substitute.For<ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>>>()),
            new ImporterSettingsViewModel(
                new ImporterSettingsHandlers(
                    Substitute.For<IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>>(),
                    GetProfile(),
                    Substitute.For<IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>>(),
                    Substitute.For<ICommandHandler<AddImporterCommand, Result<Guid, Error>>>(),
                    Substitute.For<ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>>(),
                    Substitute.For<ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>>>()),
                DesktopTestDoubles.Confirmation()),
            Appearance(),
            DesktopTestDoubles.DiagnosticsViewModel(),
            DesktopTestDoubles.WhatsNewViewModel());

    public static ManualFilingViewModel ManualFiling(INavigationService navigation) =>
        new(
            new ManualFilingHandlers(
                Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>(),
                Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>(),
                GetProfile()),
            new ManualFilingServices(
                DesktopTestDoubles.Confirmation(), navigation, NullLogger<ManualFilingViewModel>.Instance),
            timeProvider: TestClock.Provider());

    private static IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>> GetDashboard()
    {
        var getDashboard = Substitute.For<IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>>();
        getDashboard.HandleAsync(Arg.Any<GetDashboardQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<DashboardDto, Error>.Success(new DashboardDto([], [], 0, 0, 0, 0m, null)));
        return getDashboard;
    }

    private static FilingsHandlers FilingsHandlers()
    {
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));
        return new FilingsHandlers(
            getFilings,
            Substitute.For<ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>(),
            Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>>());
    }

    private static ReportsHandlers ReportsHandlers()
    {
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
        return new ReportsHandlers(
            getReports,
            Substitute.For<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>(),
            Substitute.For<ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>>(),
            Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>());
    }

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> GetProfile()
    {
        var getProfile = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        getProfile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Success(null));
        return getProfile;
    }

    private static AppearanceSettingsViewModel Appearance()
    {
        var themeService = Substitute.For<IThemeService>();
        themeService.GetPreference().Returns(ThemePreference.System);
        var localization = Substitute.For<ILocalizationService>();
        localization.CurrentCultureCode.Returns("sr-Latn");
        localization.CultureChanged.Returns(Signal.Never<string>());
        var setPreference = Substitute.For<ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>>>();
        setPreference.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        return new AppearanceSettingsViewModel(themeService, localization, setPreference, DesktopTestDoubles.RegionFormat());
    }

    private sealed class StubPage : ReactiveObject;
}
