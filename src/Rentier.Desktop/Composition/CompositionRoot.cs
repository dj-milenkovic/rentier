using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Application.Services;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;

namespace Rentier.Desktop.Composition;

/// <summary>
/// DI composition root for Desktop services.
/// Infrastructure services registered via AddInfrastructureServices in App.axaml.cs.
/// </summary>
public static class CompositionRoot
{
    /// <summary>
    /// How every production container is built. The root container is never disposed, so a scoped
    /// service resolved from it would live for the whole session (#222): <c>ValidateScopes</c> makes
    /// that throw instead, and <c>ValidateOnBuild</c> fails at startup when any registration (say, a
    /// ViewModel asking for <c>AppDbContext</c>, which is not registered) cannot be constructed.
    /// </summary>
    public static ServiceProviderOptions ServiceProviderOptions => new()
    {
        ValidateScopes = true,
        ValidateOnBuild = true,
    };

    public static IServiceCollection AddDesktopServices(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton<IThemeService, ThemeService>();
        services.AddSingleton(_ => new RegionFormatService());

        services.TryAddSingleton<ILocalizationService, LocalizationService>();

        services.AddSingleton<IAppVersionService, AppVersionService>();
        services.TryAddSingleton(_ => OperatingSystem.IsLinux() && AppPaths.IsRootDirectoryAvailable
            ? StrayDataFolder.Find(Environment.CurrentDirectory, AppPaths.RootDirectory)
            : StrayDataFolder.None);

        services.AddTransient<
            IQueryHandler<GetUserPreferenceQuery, Result<string?, Error>>,
            GetUserPreferenceQueryHandler>();
        services.AddTransient<
            ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>>,
            SetUserPreferenceCommandHandler>();

        services.AddTransient<
            IQueryHandler<GetInstalledReleaseNotesQuery, Result<IReadOnlyList<ReleaseNoteDto>, Error>>,
            GetInstalledReleaseNotesQueryHandler>();

        services.AddTransient<
            ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>,
            SaveTaxpayerProfileCommandHandler>();
        services.AddTransient<
            IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>,
            GetTaxpayerProfileQueryHandler>();
        services.AddTransient<ISyncAllCommandHandler, SyncAllCommandHandler>();

        services.AddTransient<ISyncMailboxCommandHandler, SyncMailboxCommandHandler>();
        services.AddSingleton<ReportProcessingGate>();
        services.AddTransient<ProcessReportsCommandHandler>();
        services.AddTransient<ICommandHandler<ProcessReportsCommand, Result<ProcessReportsResult, Error>>>(sp =>
            new SerializedProcessReportsCommandHandler(
                sp.GetRequiredService<ProcessReportsCommandHandler>(),
                sp.GetRequiredService<ReportProcessingGate>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<SerializedProcessReportsCommandHandler>>()));

        services.AddSingleton<ProfileSettingsViewModel>();
        services.AddSingleton<AppearanceSettingsViewModel>();
        services.AddSingleton<DiagnosticsSettingsViewModel>();
        services.AddSingleton<WhatsNewSettingsViewModel>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<FilingsViewModel>();
        services.AddSingleton<ReportsViewModel>();
        services.AddSingleton<SyncViewModel>();
        services.AddTransient<ManualFilingViewModel>();
        services.AddSingleton<MainPages>();
        services.AddSingleton<SettingsPages>();
        services.AddSingleton<NavigationEntriesFactory>();
        services.AddSingleton(sp => new ShellNavigation(
            sp.GetRequiredService<NavigationEntriesFactory>().Create(),
            sp.GetRequiredService<ManualFilingViewModel>));
        services.AddSingleton<MainWindowViewModel>();

        services.AddTransient<
            ICommandHandler<EnsureHolidaysImportedCommand, Result<VoidResult, Error>>,
            EnsureHolidaysImportedCommandHandler>();
        services.AddTransient<
            IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>,
            GetHolidayConfQueryHandler>();
        services.AddTransient<
            ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>>,
            SaveHolidayConfCommandHandler>();
        services.AddTransient<
            ICommandHandler<FetchHolidaysFromWebCommand, Result<IReadOnlyList<HolidayEntryDto>, Error>>,
            FetchHolidaysFromWebCommandHandler>();
        services.AddSingleton<HolidaySettingsViewModel>();

        services.AddTransient<
            IQueryHandler<GetMailboxesQuery, Result<IReadOnlyList<MailboxDto>, Error>>,
            GetMailboxesQueryHandler>();
        services.AddTransient<
            ICommandHandler<AddMailboxCommand, Result<Guid, Error>>,
            AddMailboxCommandHandler>();
        services.AddTransient<
            ICommandHandler<UpdateMailboxCommand, Result<VoidResult, Error>>,
            UpdateMailboxCommandHandler>();
        services.AddTransient<
            ICommandHandler<DeleteMailboxCommand, Result<VoidResult, Error>>,
            DeleteMailboxCommandHandler>();
        services.AddSingleton<MailboxSettingsViewModel>();

        services.AddTransient<
            IQueryHandler<GetImportersQuery, Result<IReadOnlyList<ImporterDto>, Error>>,
            GetImportersQueryHandler>();
        services.AddTransient<
            ICommandHandler<AddImporterCommand, Result<Guid, Error>>,
            AddImporterCommandHandler>();
        services.AddTransient<
            ICommandHandler<UpdateImporterCommand, Result<VoidResult, Error>>,
            UpdateImporterCommandHandler>();
        services.AddTransient<
            ICommandHandler<DeleteImporterCommand, Result<VoidResult, Error>>,
            DeleteImporterCommandHandler>();
        services.AddTransient<ImporterSettingsHandlers>();
        services.AddSingleton<ImporterSettingsViewModel>();

        services.AddTransient<
            IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>,
            GetFilingsQueryHandler>();
        services.AddTransient<
            ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>,
            UpdateFilingStatusCommandHandler>();
        services.AddTransient<
            ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>,
            UpdatePaymentReferenceCommandHandler>();
        services.AddTransient<
            ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>,
            UpdateFilingPaymentNotesCommandHandler>();
        services.AddTransient<
            ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>,
            DeleteFilingCommandHandler>();
        services.AddTransient<
            ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>,
            ExportFilingCommandHandler>();
        services.AddTransient<
            ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>,
            BulkDeleteFilingsCommandHandler>();
        services.AddTransient<FilingsHandlers>();

        services.AddSingleton<IConfirmationService, ConfirmationService>();
        services.AddSingleton<IFileSaveService, FileSaveService>();
        services.AddSingleton<IFolderLauncher, FolderLauncher>();
        services.AddSingleton<IReleaseNotesDialogService, ReleaseNotesDialogService>();
        services.AddTransient<IReportImportDialogService, ReportImportDialogService>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());
        services.AddSingleton<INavigationRequestSource>(sp => sp.GetRequiredService<NavigationService>());

        services.AddTransient<
            ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>,
            CalculateManualFilingCommandHandler>();
        services.AddTransient<
            ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>,
            CreateManualFilingCommandHandler>();
        services.AddTransient<ManualFilingHandlers>();
        services.AddTransient<ManualFilingServices>();

        services.AddTransient<
            IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>,
            GetDashboardQueryHandler>();

        services.AddTransient<
            IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>,
            GetReportsQueryHandler>();
        services.AddTransient<
            IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>,
            GetReportAttachmentQueryHandler>();
        services.AddTransient<
            ICommandHandler<ImportReportCommand, Result<Guid, Error>>,
            ImportReportCommandHandler>();
        services.AddTransient<
            ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>,
            DeleteReportCommandHandler>();
        services.AddTransient<
            ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>,
            BulkDeleteReportsCommandHandler>();
        services.AddTransient<ReportsHandlers>();

        return services;
    }
}
