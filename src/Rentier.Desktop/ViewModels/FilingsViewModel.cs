using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;
using Rentier.Desktop.Extensions;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Enums;
using Rentier.Application.Queries;
using Rentier.Desktop.Models;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Domain.Enums;

namespace Rentier.Desktop.ViewModels;

public sealed class FilingsViewModel : PagedSelectionViewModelBase<FilingRowViewModel>
{
    private const string EXPORT_FILE_PATTERN = "*.xml";

    private readonly FilingsHandlers _handlers;
    private readonly IFileSaveService _fileSave;

    private readonly SortState<FilingSortColumn> _sort = new(FilingSortColumn.FilingDeadline, descending: true);
    private Guid? _reportIdFilter;
    private readonly ObservableAsPropertyHelper<bool> _hasReportFilter;

    // Fires whenever the list scope (ReportIdFilter) is assigned — also when re-assigned
    // the same value — because the setter always resets to page 1 and the rows must follow.
    private readonly Signal<RxVoid> _scopeAssigned = new();

    public Guid? ReportIdFilter
    {
        get => _reportIdFilter;
        set
        {
            this.RaiseAndSetIfChanged(ref _reportIdFilter, value);
            Paging.ResetToFirstPage();
            if (value.HasValue)
                ClearFilters();
            this.RaisePropertyChanged(nameof(IsFilterRowEnabled));
            _scopeAssigned.OnNext(RxVoid.Default);
        }
    }

    private FilingNotesEditorViewModel? _notesEditor;

    /// <summary>The open payment notes editor; null when closed.</summary>
    public FilingNotesEditorViewModel? NotesEditor
    {
        get => _notesEditor;
        private set
        {
            this.RaiseAndSetIfChanged(ref _notesEditor, value);
            this.RaisePropertyChanged(nameof(IsNotesEditorOpen));
        }
    }

    public bool IsNotesEditorOpen => _notesEditor is not null;

    public FilingSortColumn? SortColumn => _sort.Column;
    public bool SortDescending => _sort.Descending;

    public bool HasReportFilter => _hasReportFilter.Value;

    public string EmptyStateMessage => HasActiveFilters
        ? T(nameof(Strings.Filter_NoResults))
        : T(nameof(Strings.Filings_Empty));

    protected override string PageIndicatorFormat => T(nameof(Strings.Filings_Page_Indicator));

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        this.RaisePropertyChanged(nameof(EmptyStateMessage));
    }
    protected override string DeleteConfirmButtonText => T(nameof(Strings.Filings_Delete_Confirm_Button));
    protected override string DeleteCancelButtonText => T(nameof(Strings.Filings_Delete_Cancel_Button));

    /// <summary>False when a ReportIdFilter is active (flyout filters are disabled while browsing by report).</summary>
    public bool IsFilterRowEnabled => _reportIdFilter == null;

    /// <summary>Filter flyout for the Status column (multi-select enum).</summary>
    public EnumFilterFlyoutViewModel<FilingStatus> StatusFilter { get; }

    /// <summary>Filter flyout for the Income Type column (multi-select enum).</summary>
    public EnumFilterFlyoutViewModel<IncomeType> IncomeTypeFilter { get; }

    /// <summary>Filter flyout for the Paying Entity column (text search).</summary>
    public TextFilterFlyoutViewModel PayingEntityFilter { get; }

    /// <summary>Filter flyout for the Payment Reference column (text search).</summary>
    public TextFilterFlyoutViewModel PaymentReferenceFilter { get; }

    /// <summary>Filter flyout for the Deadline column (text search on formatted date string).</summary>
    public TextFilterFlyoutViewModel DeadlineFilter { get; }

    public ReactiveCommand<RxVoid, RxVoid> ClearReportFilterCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> NewFilingCommand { get; }
    public ReactiveCommand<(Guid Id, FilingStatus NewStatus), RxVoid> AdvanceStatusCommand { get; }
    public ReactiveCommand<(Guid Id, string? Reference), RxVoid> SavePaymentRefCommand { get; }
    public ReactiveCommand<Guid, RxVoid> DeleteCommand { get; }
    public ReactiveCommand<Guid, RxVoid> ExportCommand { get; }
    public ReactiveCommand<Guid, RxVoid> EditNotesCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> BulkDeleteCommand { get; }
    public ReactiveCommand<(string ColumnTag, bool? CurrentDirection), RxVoid> ApplySortCommand { get; }

    public FilingsViewModel(
        FilingsHandlers handlers,
        IConfirmationService confirmation,
        IFileSaveService fileSave,
        INavigationService navigation,
        ISequencer? scheduler = null,
        ILocalizationService? localization = null) : base(confirmation, scheduler ?? RxSchedulers.MainThreadScheduler, localization)
    {
        _handlers = handlers;
        _fileSave = fileSave;

        _sort.PropertyChanged += (_, e) => this.RaisePropertyChanged(
            e.PropertyName == nameof(SortState<FilingSortColumn>.Column)
                ? nameof(SortColumn)
                : nameof(SortDescending));

        StatusFilter = new EnumFilterFlyoutViewModel<FilingStatus>(new[]
        {
            new CheckableItem<FilingStatus>(T(nameof(Strings.Filter_StatusInit)),  FilingStatus.Init),
            new CheckableItem<FilingStatus>(T(nameof(Strings.Filter_StatusFiled)), FilingStatus.Filed),
            new CheckableItem<FilingStatus>(T(nameof(Strings.Filter_StatusPaid)),  FilingStatus.Paid),
        });
        IncomeTypeFilter = new EnumFilterFlyoutViewModel<IncomeType>(new[]
        {
            new CheckableItem<IncomeType>(T(nameof(Strings.Filter_IncomeDividend)), IncomeType.Dividend),
            new CheckableItem<IncomeType>(T(nameof(Strings.Filter_IncomeInterest)), IncomeType.Interest),
        });
        PayingEntityFilter = new TextFilterFlyoutViewModel();
        PaymentReferenceFilter = new TextFilterFlyoutViewModel();
        DeadlineFilter = TextFilterFlyoutViewModel.ForIsoDates();
        RegisterFilters(
            StatusFilter, IncomeTypeFilter, PayingEntityFilter, PaymentReferenceFilter, DeadlineFilter);

        _hasReportFilter = this.WhenAnyValue(x => x.ReportIdFilter)
            .Select(id => id.HasValue)
            .ToProperty(this, x => x.HasReportFilter, scheduler: _scheduler);

        ClearReportFilterCommand = ReactiveCommand.Create(
            () => { ReportIdFilter = null; },
            this.WhenAnyValue(x => x.HasReportFilter),
            outputScheduler: _scheduler);

        NewFilingCommand = ReactiveCommand.Create(
            navigation.NavigateToManualFiling,
            outputScheduler: _scheduler);

        AdvanceStatusCommand = ReactiveCommand.CreateFromTask<(Guid Id, FilingStatus NewStatus)>(
            (args, ct) => ReloadPreservingErrorAsync(
                _handlers.UpdateStatus.HandleAsync(new UpdateFilingStatusCommand(args.Id, args.NewStatus), ct), ct),
            outputScheduler: _scheduler);

        SavePaymentRefCommand = ReactiveCommand.CreateFromTask<(Guid Id, string? Reference)>(
            (args, ct) => ReloadPreservingErrorAsync(
                _handlers.UpdateReference.HandleAsync(new UpdatePaymentReferenceCommand(args.Id, args.Reference), ct), ct),
            outputScheduler: _scheduler);

        DeleteCommand = ReactiveCommand.CreateFromTask<Guid>(
            OnDeleteAsync,
            outputScheduler: _scheduler);

        ExportCommand = ReactiveCommand.CreateFromTask<Guid>(
            OnExportAsync,
            outputScheduler: _scheduler);

        EditNotesCommand = ReactiveCommand.Create<Guid>(
            OpenNotesEditor,
            outputScheduler: _scheduler);

        BulkDeleteCommand = ReactiveCommand.CreateFromTask(
            OnBulkDeleteAsync,
            this.WhenAnyValue(x => x.HasSelection),
            outputScheduler: _scheduler);

        ApplySortCommand = ReactiveCommand.CreateFromTask<(string ColumnTag, bool? CurrentDirection)>(
            OnApplySortAsync,
            outputScheduler: _scheduler);
    }

    protected override void OnActivated(MultipleDisposable disposables)
    {
        ReloadOn(_scopeAssigned)
            .DisposeWith(disposables);

        SurfaceErrors(disposables,
            NewFilingCommand.ThrownExceptions,
            AdvanceStatusCommand.ThrownExceptions,
            SavePaymentRefCommand.ThrownExceptions,
            DeleteCommand.ThrownExceptions,
            ExportCommand.ThrownExceptions,
            EditNotesCommand.ThrownExceptions,
            BulkDeleteCommand.ThrownExceptions,
            ApplySortCommand.ThrownExceptions);
    }

    protected override void OnPageLoaded() =>
        this.RaisePropertyChanged(nameof(EmptyStateMessage));

    protected override async Task<Result<PageOf<FilingRowViewModel>, Error>> QueryPageAsync(
        int page, int pageSize, CancellationToken ct)
    {
        var sortColumn = _sort.Column ?? FilingSortColumn.FilingDeadline;
        var deadlineText = DeadlineFilter.GetCommittedValue();
        var deadline = DateInput.ParseIso(deadlineText);
        var deadlineSearch = deadline is null ? deadlineText : null;
        var columnFilter = _reportIdFilter.HasValue ? null : new FilingColumnFilter(
            PayingEntity: PayingEntityFilter.GetCommittedValue(),
            FilingDeadline: deadline,
            PaymentReference: PaymentReferenceFilter.GetCommittedValue(),
            Statuses: StatusFilter.GetCommittedValues(),
            IncomeTypes: IncomeTypeFilter.GetCommittedValues(),
            FilingDeadlineText: deadlineSearch);

        var query = new GetFilingsQuery(page, pageSize, _reportIdFilter, sortColumn, _sort.Descending, columnFilter);
        var result = await BackgroundWork.RunAsync(() => _handlers.GetFilings.HandleAsync(query, ct), ct);

        if (!result.IsSuccess)
            return Result<PageOf<FilingRowViewModel>, Error>.Failure(result.Error);

        var rows = result.Value.Rows
            .Select(dto => FilingRowViewModel.From(
                dto,
                args => AdvanceStatusCommand.Execute(args).Subscribe(),
                id => ExportCommand.Execute(id).Subscribe(),
                id => DeleteCommand.Execute(id).Subscribe(),
                Localization,
                id => EditNotesCommand.Execute(id).Subscribe()))
            .ToList();

        return Result<PageOf<FilingRowViewModel>, Error>.Success(
            new PageOf<FilingRowViewModel>(rows, result.Value.TotalCount, result.Value.TotalPages));
    }

    /// <summary>Runs a row update, reloads the page, and keeps the update's error visible after the reload.</summary>
    private async Task ReloadPreservingErrorAsync(Task<Result<VoidResult, Error>> update, CancellationToken ct)
    {
        var result = await update;
        await LoadPageAsync(ct);
        if (!result.IsSuccess)
            ErrorMessage = result.Error.Message;
    }

    private void OpenNotesEditor(Guid id)
    {
        var row = Rows.FirstOrDefault(r => r.Id == id);
        if (row is not { CanEditPaymentNotes: true })
            return;

        NotesEditor = new FilingNotesEditorViewModel(
            row.Id,
            string.Format(CultureInfo.CurrentCulture, T(nameof(Strings.Filings_Notes_Title)), row.PayingEntity, row.DeadlineDisplay),
            row.PaymentNotes,
            _handlers.UpdatePaymentNotes,
            Localization,
            _scheduler,
            CloseNotesEditorAsync);
    }

    private async Task CloseNotesEditorAsync(bool reload, CancellationToken ct)
    {
        NotesEditor = null;
        if (!reload)
            return;

        try
        {
            await LoadPageAsync(ct);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    private async Task OnDeleteAsync(Guid id, CancellationToken ct)
    {
        var visibleCount = Rows.Count;
        if (!await ConfirmDeleteAsync(
                T(nameof(Strings.Filings_Delete_Confirmation_Title)), T(nameof(Strings.Filings_Delete_Confirmation_Message))))
            return;

        var command = new DeleteFilingCommand(id);
        var result = await BackgroundWork.RunAsync(() => _handlers.DeleteFiling.HandleAsync(command, ct), ct);
        if (!result.IsSuccess)
        {
            ErrorMessage = result.Error.Message;
            return;
        }

        await ReloadAfterRemovalAsync(removedCount: 1, visibleCount, ct);
    }

    private async Task OnExportAsync(Guid id, CancellationToken ct)
    {
        var command = new ExportFilingCommand(id);
        var result = await BackgroundWork.RunAsync(() => _handlers.ExportFiling.HandleAsync(command, ct), ct);
        if (!result.IsSuccess)
        {
            ErrorMessage = ExportErrorText(result.Error);
            return;
        }

        await _fileSave.SaveAsync(new FileSaveRequest(
            T(nameof(Strings.Filings_Export_SaveDialog_Title)),
            result.Value.SuggestedFileName,
            result.Value.Bytes,
            T(nameof(Strings.Filings_Export_Filter_Xml)),
            [EXPORT_FILE_PATTERN]));
    }

    private string ExportErrorText(Error error) => error.Code switch
    {
        ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_FULL_NAME => T(nameof(Strings.Filings_Export_Error_InvalidCharacter_FullName)),
        ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_ADDRESS => T(nameof(Strings.Filings_Export_Error_InvalidCharacter_Address)),
        ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PHONE_NUMBER => T(nameof(Strings.Filings_Export_Error_InvalidCharacter_PhoneNumber)),
        ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_EMAIL => T(nameof(Strings.Filings_Export_Error_InvalidCharacter_Email)),
        ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES => T(nameof(Strings.Filings_Export_Error_InvalidCharacter_PaymentNotes)),
        _ => error.Message,
    };

    private async Task OnBulkDeleteAsync(CancellationToken ct)
    {
        var visibleCount = Rows.Count;
        var selectedIds = Rows
            .Where(r => r.IsSelected)
            .Select(r => r.Id)
            .ToList();

        if (selectedIds.Count == 0) return;

        var message = string.Format(CultureInfo.CurrentCulture, T(nameof(Strings.BulkDelete_Filings_Confirmation_Message)), selectedIds.Count);
        if (!await ConfirmDeleteAsync(T(nameof(Strings.Filings_Delete_Confirmation_Title)), message))
            return;

        var command = new BulkDeleteFilingsCommand(selectedIds);
        var result = await BackgroundWork.RunAsync(() => _handlers.BulkDeleteFilings.HandleAsync(command, ct), ct);

        if (!result.IsSuccess)
        {
            ErrorMessage = T(nameof(Strings.BulkDelete_Error_Failed));
            return;
        }

        await ReloadAfterRemovalAsync(selectedIds.Count, visibleCount, ct);
    }

    private async Task OnApplySortAsync((string ColumnTag, bool? CurrentDirection) args, CancellationToken ct)
    {
        if (!Enum.TryParse<FilingSortColumn>(args.ColumnTag, out var newColumn))
            return;

        if (_sort.Cycle(newColumn))
            Paging.ResetToFirstPage();

        await LoadPageAsync(ct);
    }
}
