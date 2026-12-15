using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Disposables;
using Rentier.Desktop.Extensions;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Queries;
using Rentier.Desktop.Models;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Domain.Enums;

namespace Rentier.Desktop.ViewModels;

public sealed class ReportsViewModel : PagedSelectionViewModelBase<ReportRowViewModel>
{
    private readonly ReportsHandlers _handlers;
    private readonly IReportImportDialogService _importDialog;
    private readonly IFileSaveService _fileSave;

    private const string DOWNLOAD_FILE_PATTERN = "*.csv";

    private bool _sortDescending = true;

    // Filter flyout ViewModels
    public TextFilterFlyoutViewModel NameFilter { get; }
    public TextFilterFlyoutViewModel ImporterFilter { get; }
    public TextFilterFlyoutViewModel ImportDateFilter { get; }
    public TextFilterFlyoutViewModel EmailDateFilter { get; }
    public TextFilterFlyoutViewModel FilingCountFilter { get; }
    public EnumFilterFlyoutViewModel<ReportStatus> StatusFilter { get; }

    protected override string PageIndicatorFormat => T(nameof(Strings.Reports_Page_Indicator));
    protected override string DeleteConfirmButtonText => T(nameof(Strings.Reports_Delete_Confirm_Button));
    protected override string DeleteCancelButtonText => T(nameof(Strings.Reports_Delete_Cancel_Button));

    /// <summary>When true, reports are sorted newest-first. Changing this property resets the page to 1.</summary>
    public bool SortDescending
    {
        get => _sortDescending;
        set
        {
            if (value == _sortDescending)
                return;

            this.RaiseAndSetIfChanged(ref _sortDescending, value);
            Paging.ResetToFirstPage();
        }
    }

    public ReactiveCommand<RxVoid, RxVoid> ImportCommand { get; }
    public ReactiveCommand<Guid, RxVoid> DeleteCommand { get; }
    public ReactiveCommand<Guid, RxVoid> ViewFilingsCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> BulkDeleteCommand { get; }
    public ReactiveCommand<Guid, RxVoid> DownloadCommand { get; }

    // Keep LoadReportsCommand as an alias for backward compat with existing AXAML / tests
    public ReactiveCommand<RxVoid, RxVoid> LoadReportsCommand => LoadPageCommand;

    public ReportsViewModel(
        ReportsHandlers handlers,
        IConfirmationService confirmation,
        IReportImportDialogService importDialog,
        IFileSaveService fileSave,
        INavigationService navigation,
        ISequencer? scheduler = null,
        ILocalizationService? localization = null) : base(confirmation, scheduler ?? RxSchedulers.MainThreadScheduler, localization)
    {
        _handlers = handlers;
        _importDialog = importDialog;
        _fileSave = fileSave;

        NameFilter = new TextFilterFlyoutViewModel();
        ImporterFilter = new TextFilterFlyoutViewModel();
        ImportDateFilter = new TextFilterFlyoutViewModel();
        EmailDateFilter = new TextFilterFlyoutViewModel();
        FilingCountFilter = new TextFilterFlyoutViewModel();
        StatusFilter = new EnumFilterFlyoutViewModel<ReportStatus>(new[]
        {
            new CheckableItem<ReportStatus>(T(nameof(Strings.ReportStatus_Init)), ReportStatus.Init),
            new CheckableItem<ReportStatus>(T(nameof(Strings.ReportStatus_Processed)), ReportStatus.Processed),
            new CheckableItem<ReportStatus>(T(nameof(Strings.ReportStatus_Error)), ReportStatus.Error),
            new CheckableItem<ReportStatus>(T(nameof(Strings.ReportStatus_PartialError)), ReportStatus.PartialError),
        });
        RegisterFilters(
            NameFilter, ImporterFilter, ImportDateFilter, EmailDateFilter, FilingCountFilter, StatusFilter);

        ImportCommand = ReactiveCommand.CreateFromTask(
            ImportAsync, outputScheduler: _scheduler);

        DeleteCommand = ReactiveCommand.CreateFromTask<Guid>(
            DeleteAsync, outputScheduler: _scheduler);

        ViewFilingsCommand = ReactiveCommand.Create<Guid>(
            id => navigation.NavigateToFilings(id), outputScheduler: _scheduler);

        DownloadCommand = ReactiveCommand.CreateFromTask<Guid>(
            DownloadAsync, outputScheduler: _scheduler);

        BulkDeleteCommand = ReactiveCommand.CreateFromTask(
            OnBulkDeleteAsync,
            this.WhenAnyValue(x => x.HasSelection),
            outputScheduler: _scheduler);
    }

    protected override void OnActivated(MultipleDisposable disposables)
    {
        // Sort descending change triggers reload
        this.WhenAnyValue(x => x.SortDescending)
            .Skip(1)
            .Select(_ => RxVoid.Default)
            .InvokeCommand(LoadPageCommand)
            .DisposeWith(disposables);

        SurfaceErrors(disposables,
            ImportCommand.ThrownExceptions,
            DeleteCommand.ThrownExceptions,
            ViewFilingsCommand.ThrownExceptions,
            BulkDeleteCommand.ThrownExceptions,
            DownloadCommand.ThrownExceptions);
    }

    protected override async Task<Result<PageOf<ReportRowViewModel>, Error>> QueryPageAsync(
        int page, int pageSize, CancellationToken ct)
    {
        // UI state is read here, on the UI thread; only the handler runs on the pool (#190).
        var query = new GetReportsQuery(page, pageSize, _sortDescending, BuildFilter());
        var result = await BackgroundWork.RunAsync(() => _handlers.GetReports.HandleAsync(query, ct), ct);

        if (!result.IsSuccess)
            return Result<PageOf<ReportRowViewModel>, Error>.Failure(result.Error);

        var rows = result.Value.Rows.Select(ReportRowViewModel.From).ToList();
        return Result<PageOf<ReportRowViewModel>, Error>.Success(
            new PageOf<ReportRowViewModel>(rows, result.Value.TotalCount, result.Value.TotalPages));
    }

    private ReportColumnFilter? BuildFilter()
    {
        var nameContains = NameFilter.GetCommittedValue();
        var importerContains = ImporterFilter.GetCommittedValue();
        // Dates are stored as ISO text: a whole date in the user's region format is searched as ISO (#269).
        var importDateContains = DateInput.ToIsoSearchTerm(ImportDateFilter.GetCommittedValue(), CultureInfo.CurrentCulture);
        var emailDateContains = DateInput.ToIsoSearchTerm(EmailDateFilter.GetCommittedValue(), CultureInfo.CurrentCulture);
        var filingCountText = FilingCountFilter.GetCommittedValue();
        var statusFilters = StatusFilter.GetCommittedValues();

        int? filingCountValue = null;
        if (int.TryParse(filingCountText, out var parsed))
            filingCountValue = parsed;

        if (nameContains is null && importerContains is null && importDateContains is null &&
            emailDateContains is null && filingCountValue is null && statusFilters is null)
            return null;

        return new ReportColumnFilter(
            NameContains: nameContains,
            ImporterContains: importerContains,
            ImportDateContains: importDateContains,
            EmailDateContains: emailDateContains,
            FilingCountValue: filingCountValue,
            StatusFilters: statusFilters);
    }

    private async Task ImportAsync(CancellationToken ct = default)
    {
        var selection = await _importDialog.PickReportAsync();
        if (selection is null)
            return;

        await RunBusyAsync(async () =>
        {
            var command = new ImportReportCommand(selection.ImporterId, selection.FileName, selection.Content);
            var result = await BackgroundWork.RunAsync(() => _handlers.ImportReport.HandleAsync(command, ct), ct);
            // Reload even after a failed import (it may have stored part of the report), then
            // restore the import error, which the reload cleared.
            var errorToPreserve = result.IsSuccess ? null : result.Error.Message;
            await LoadPageAsync(ct);
            if (errorToPreserve is not null)
                ErrorMessage = errorToPreserve;
        });
    }

    private async Task DeleteAsync(Guid reportId, CancellationToken ct = default)
    {
        var visibleCount = Rows.Count;
        var confirmed = await ConfirmDeleteAsync(
            T(nameof(Strings.Reports_Delete_Confirmation_Title)),
            T(nameof(Strings.Reports_Delete_Confirmation_Message)));
        if (!confirmed)
            return;

        await RunBusyAsync(
            () => BackgroundWork.RunAsync(
                () => _handlers.DeleteReport.HandleAsync(new DeleteReportCommand(reportId), ct), ct),
            _ => ReloadAfterRemovalAsync(removedCount: 1, visibleCount, ct));
    }

    private async Task OnBulkDeleteAsync(CancellationToken ct)
    {
        var visibleCount = Rows.Count;
        var selectedIds = Rows
            .Where(r => r.IsSelected)
            .Select(r => r.Id)
            .ToList();

        if (selectedIds.Count == 0) return;

        var message = string.Format(
            T(nameof(Strings.BulkDelete_Reports_Confirmation_Message)), selectedIds.Count);
        if (!await ConfirmDeleteAsync(T(nameof(Strings.BulkDelete_Reports_Confirmation_Title)), message))
            return;

        var command = new BulkDeleteReportsCommand(selectedIds);
        var result = await BackgroundWork.RunAsync(() => _handlers.BulkDeleteReports.HandleAsync(command, ct), ct);

        if (!result.IsSuccess)
        {
            ErrorMessage = T(nameof(Strings.BulkDelete_Error_Failed));
            return;
        }

        await ReloadAfterRemovalAsync(selectedIds.Count, visibleCount, ct);
    }

    /// <summary>Loads one report's CSV on demand (the grid never holds it, #191) and offers it as a download.</summary>
    private async Task DownloadAsync(Guid reportId, CancellationToken ct)
    {
        // A previous download's error must not stay visible after this one succeeds.
        ErrorMessage = null;
        var result = await BackgroundWork.RunAsync(
            () => _handlers.GetAttachment.HandleAsync(new GetReportAttachmentQuery(reportId), ct), ct);

        if (!result.IsSuccess)
        {
            ErrorMessage = result.Error.Code switch
            {
                ErrorCodes.REPORT_NOT_FOUND => T(nameof(Strings.Reports_Download_Error_NotFound)),
                ErrorCodes.REPORT_ATTACHMENT_MISSING => T(nameof(Strings.Reports_Download_Error_NoAttachment)),
                _ => result.Error.Message,
            };
            return;
        }

        // After the await, so on the UI thread, which the native save dialog needs. A cancelled
        // dialog (false) is not an error.
        await _fileSave.SaveAsync(new FileSaveRequest(
            T(nameof(Strings.Reports_Download_SaveDialog_Title)),
            result.Value.SuggestedFileName,
            result.Value.Content,
            T(nameof(Strings.Reports_Download_Filter_Csv)),
            [DOWNLOAD_FILE_PATTERN]));
    }
}
