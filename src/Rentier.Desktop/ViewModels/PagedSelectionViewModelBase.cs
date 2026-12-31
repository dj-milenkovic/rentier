using System.Globalization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Disposables;
using Rentier.Desktop.Extensions;
using ReactiveUI;
using Rentier.Application.Common;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.ViewModels;

/// <summary>One page of rows plus the totals the pager needs.</summary>
public sealed record PageOf<TRow>(IReadOnlyList<TRow> Rows, int TotalCount, int TotalPages);

/// <summary>
/// Base for server-side paged lists with row selection and column filters (Filings, Reports).
/// <para>
/// Owns the load / page / filter state machine so derived ViewModels only describe their
/// query (<see cref="QueryPageAsync"/>) and their page-specific commands. The rule
/// "anything that changes the query goes back to page 1" lives in <see cref="PagedQueryState"/>
/// and is applied here for column filters; derived classes call
/// <see cref="PagedQueryState.ResetToFirstPage"/> on <see cref="Paging"/> for their own inputs.
/// </para>
/// </summary>
public abstract class PagedSelectionViewModelBase<TRow> : BusyViewModelBase, IActivatableViewModel
    where TRow : ReactiveObject, ISelectableRow
{
    public ViewModelActivator Activator { get; } = new();

    protected readonly ISequencer _scheduler;
    private readonly IConfirmationService _confirmation;
    private int _selectedCount;
    private bool _isUpdatingSelection;
    private bool _hasActiveFilters;
    private IReadOnlyList<IColumnFilter> _filters = [];
    protected readonly MultipleDisposable _rowSubscriptions = new();

    private readonly ObservableAsPropertyHelper<bool> _hasSelection;

    public ObservableCollection<TRow> Rows { get; } = new();

    /// <summary>Current page and totals; the single owner of paging state.</summary>
    protected PagedQueryState Paging { get; } = new();

    protected override void OnIsLoadingChanged()
    {
        this.RaisePropertyChanged(nameof(HasPreviousPage));
        this.RaisePropertyChanged(nameof(HasNextPage));
        RaiseEmptyStateChanged();
    }

    public int CurrentPage => Paging.CurrentPage;
    public int TotalPages => Paging.TotalPages;
    public int TotalCount => Paging.TotalCount;
    public bool HasPreviousPage => Paging.HasPreviousPage && !IsLoading;
    public bool HasNextPage => Paging.HasNextPage && !IsLoading;
    public string PageIndicator => string.Format(CultureInfo.CurrentCulture, PageIndicatorFormat, CurrentPage, TotalPages);

    /// <summary>Localized "Page {0} of {1}" format for this list.</summary>
    protected abstract string PageIndicatorFormat { get; }

    /// <summary>Localized confirm / cancel button texts of this list's delete confirmation.</summary>
    protected abstract string DeleteConfirmButtonText { get; }
    protected abstract string DeleteCancelButtonText { get; }

    public int SelectedCount
    {
        get => _selectedCount;
        protected set => this.RaiseAndSetIfChanged(ref _selectedCount, value);
    }

    public bool HasSelection => _hasSelection.Value;
    public string DeleteSelectedLabel => string.Format(CultureInfo.CurrentCulture, T(nameof(Strings.BulkDelete_Button_Template)), SelectedCount);
    public bool HasItems => Rows.Count > 0;
    public bool IsEmpty => Rows.Count == 0 && !IsLoading;
    public bool IsEmptyWithFilters => IsEmpty && HasActiveFilters;

    /// <summary>True when at least one registered column filter is committed.</summary>
    public bool HasActiveFilters
    {
        get => _hasActiveFilters;
        private set
        {
            if (value == _hasActiveFilters) return;
            _hasActiveFilters = value;
            this.RaisePropertyChanged(nameof(HasActiveFilters));
            this.RaisePropertyChanged(nameof(IsEmptyWithFilters));
        }
    }

    public ReactiveCommand<RxVoid, RxVoid> SelectAllCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearSelectionCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> LoadPageCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> PreviousPageCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> NextPageCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearErrorCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearFiltersCommand { get; }

    public bool? IsAllSelected
    {
        get
        {
            if (Rows.Count == 0 || _selectedCount == 0) return false;
            if (_selectedCount == Rows.Count) return true;
            return null;
        }
        set
        {
            if (_isUpdatingSelection) return;
            _isUpdatingSelection = true;
            try
            {
                if (value == true)
                    SelectAllCommand.Execute().Subscribe();
                else if (value == false)
                    ClearSelectionCommand.Execute().Subscribe();
            }
            finally
            {
                _isUpdatingSelection = false;
                this.RaisePropertyChanged(nameof(IsAllSelected));
            }
        }
    }

    /// <summary>Resolves UI text in the user's language (neutral English without DI).</summary>
    protected ILocalizationService Localization { get; }

    protected string T(string key) => Localization[key];

    protected PagedSelectionViewModelBase(IConfirmationService confirmation, ISequencer scheduler, ILocalizationService? localization = null)
    {
        Localization = localization ?? LocalizationService.CreateEnglish();
        _confirmation = confirmation;
        _scheduler = scheduler;
        Paging.PropertyChanged += OnPagingChanged;

        _hasSelection = this.WhenAnyValue(x => x.SelectedCount)
            .Select(c => c > 0)
            .ToProperty(this, x => x.HasSelection, scheduler: _scheduler);

        this.WhenAnyValue(x => x.SelectedCount)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(DeleteSelectedLabel)));

        Localization.CultureChanged.Subscribe(_ => OnCultureChanged());

        var hasItemsObservable = this.WhenAnyValue(x => x.HasItems);
        var hasSelectionObservable = this.WhenAnyValue(x => x.HasSelection);

        SelectAllCommand = ReactiveCommand.Create(
            () =>
            {
                foreach (var row in Rows)
                    row.IsSelected = true;
            },
            hasItemsObservable,
            outputScheduler: _scheduler);

        ClearSelectionCommand = ReactiveCommand.Create(
            () =>
            {
                foreach (var row in Rows)
                    row.IsSelected = false;
            },
            hasSelectionObservable,
            outputScheduler: _scheduler);

        LoadPageCommand = ReactiveCommand.CreateFromTask(
            LoadPageAsync, outputScheduler: _scheduler);

        PreviousPageCommand = ReactiveCommand.CreateFromTask(
            async (CancellationToken ct) =>
            {
                Paging.MoveToPreviousPage();
                await LoadPageAsync(ct);
            },
            this.WhenAnyValue(x => x.HasPreviousPage),
            outputScheduler: _scheduler);

        NextPageCommand = ReactiveCommand.CreateFromTask(
            async (CancellationToken ct) =>
            {
                Paging.MoveToNextPage();
                await LoadPageAsync(ct);
            },
            this.WhenAnyValue(x => x.HasNextPage),
            outputScheduler: _scheduler);

        ClearErrorCommand = ReactiveCommand.Create(
            () => { ErrorMessage = null; },
            outputScheduler: _scheduler);

        ClearFiltersCommand = ReactiveCommand.CreateFromTask(
            async (CancellationToken ct) =>
            {
                ClearFilters();
                await ReloadFromFirstPageAsync(ct);
            },
            this.WhenAnyValue(x => x.HasActiveFilters),
            outputScheduler: _scheduler);

        this.WhenActivated((MultipleDisposable disposables) =>
        {
            LoadPageCommand.Execute().Subscribe().DisposeWith(disposables);

            ReloadOn(_filters.Select(f => f.Applied)
                    .ToArray()
                    .Merge()
                    .ObserveOn(_scheduler)
                    .Do(_ => Paging.ResetToFirstPage())
                    .Select(_ => RxVoid.Default))
                .DisposeWith(disposables);

            new ActionDisposable(() => _rowSubscriptions.Clear())
                .DisposeWith(disposables);

            SurfaceErrors(disposables,
                LoadPageCommand.ThrownExceptions,
                PreviousPageCommand.ThrownExceptions,
                NextPageCommand.ThrownExceptions,
                ClearFiltersCommand.ThrownExceptions);

            OnActivated(disposables);
        });
    }

    /// <summary>
    /// Fetches one page for the current filters and sort order. Called on the UI thread, one call at a
    /// time (see <see cref="LoadPageAsync"/>). Implementations capture UI state first, run the handler
    /// through <see cref="BackgroundWork.RunAsync{T}"/>, and map rows after the await (#190).
    /// </summary>
    protected abstract Task<Result<PageOf<TRow>, Error>> QueryPageAsync(
        int page, int pageSize, CancellationToken ct);

    /// <summary>Hook for page-specific activation wiring; runs after the initial load is started.</summary>
    protected virtual void OnActivated(MultipleDisposable disposables)
    {
    }

    /// <summary>Hook invoked after a page was loaded into <see cref="Rows"/>.</summary>
    protected virtual void OnPageLoaded()
    {
    }

    /// <summary>
    /// Registers the column filter flyouts of this list. Applying any of them resets to page 1
    /// and reloads; <see cref="HasActiveFilters"/> and <see cref="ClearFiltersCommand"/> follow them.
    /// Call once from the derived constructor.
    /// </summary>
    protected void RegisterFilters(params IColumnFilter[] filters)
    {
        _filters = filters;
        foreach (var filter in filters)
            filter.PropertyChanged += OnFilterChanged;
    }

    /// <summary>Clears every registered column filter without reloading.</summary>
    protected void ClearFilters()
    {
        foreach (var filter in _filters)
            filter.Clear();
    }

    /// <summary>
    /// Runs <see cref="LoadPageCommand"/> on every trigger, also while a load is running: the newer
    /// load supersedes it and cancels the one this method started before. <c>InvokeCommand</c> would
    /// drop such a trigger and leave the old rows. Failures surface through the command's
    /// <c>ThrownExceptions</c>. Disposing the result stops listening and cancels the running load.
    /// </summary>
    protected IDisposable ReloadOn(IObservable<RxVoid> triggers)
    {
        var latest = new SwapDisposable();
        var listening = triggers.Subscribe(
            _ => latest.Disposable = LoadPageCommand.Execute().Subscribe(_ => { }, _ => { }));
        return new MultipleDisposable(listening, latest);
    }

    /// <summary>Routes unhandled command exceptions into <see cref="ErrorMessage"/>.</summary>
    protected void SurfaceErrors(MultipleDisposable disposables, params IObservable<Exception>[] errors)
    {
        foreach (var source in errors)
            source.Subscribe(ex => ErrorMessage = ex.Message).DisposeWith(disposables);
    }

    /// <summary>The query changed shape: go back to page 1 and reload.</summary>
    protected Task ReloadFromFirstPageAsync(CancellationToken ct)
    {
        Paging.ResetToFirstPage();
        return LoadPageAsync(ct);
    }

    /// <summary>Asks the user to confirm a delete with this list's localized button texts.</summary>
    protected Task<bool> ConfirmDeleteAsync(string title, string message) =>
        _confirmation.ConfirmAsync(new ConfirmationRequest(
            title, message, DeleteConfirmButtonText, DeleteCancelButtonText));

    /// <summary>
    /// Reloads after <paramref name="removedCount"/> of the <paramref name="visibleCountBeforeRemoval"/>
    /// rows the user acted on were deleted. The visible count must be captured before the delete is
    /// awaited: another reload may replace <see cref="Rows"/> meanwhile.
    /// </summary>
    protected Task ReloadAfterRemovalAsync(int removedCount, int visibleCountBeforeRemoval, CancellationToken ct)
    {
        Paging.StepBackIfPageEmptied(removedCount, visibleCountBeforeRemoval);
        return LoadPageAsync(ct);
    }

    // Page queries run on the thread pool (#190) but share one handler and so one DbContext, which
    // must not run two operations at once. Loads are therefore serialized, and a load that a newer
    // one superseded is dropped so a slow older page can never overwrite a newer one.
    [SuppressMessage("Major Code Smell", "S2930:IDisposables should be disposed",
        Justification = "AvailableWaitHandle is never read, so the SemaphoreSlim holds no unmanaged resource.")]
    private readonly SemaphoreSlim _queryGate = new(1, 1);
    private int _loadGeneration;

    protected Task LoadPageAsync(CancellationToken ct = default)
    {
        var generation = Interlocked.Increment(ref _loadGeneration);
        return RunBusyAsync(async () =>
        {
            var result = await QueryUnlessAbandonedAsync(generation, ct);
            if (result is null || IsSuperseded(generation))
                return;

            if (!result.IsSuccess)
                ErrorMessage = result.Error.Message;
            else
                ApplyPage(result.Value);
        });
    }

    /// <summary>
    /// Runs the page query once it is this load's turn. Returns <c>null</c> for an abandoned load,
    /// one that was superseded or cancelled: it has no rows and no error to show.
    /// </summary>
    private async Task<Result<PageOf<TRow>, Error>?> QueryUnlessAbandonedAsync(int generation, CancellationToken ct)
    {
        try
        {
            await _queryGate.WaitAsync(ct);
            try
            {
                return IsSuperseded(generation)
                    ? null
                    : await QueryPageAsync(Paging.CurrentPage, Paging.PageSize, ct);
            }
            finally
            {
                _queryGate.Release();
            }
        }
        catch (Exception ex) when (IsSuperseded(generation) || (ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return null;
        }
    }

    private bool IsSuperseded(int generation) => generation != Volatile.Read(ref _loadGeneration);

    private void ApplyPage(PageOf<TRow> page)
    {
        Rows.Clear();
        foreach (var row in page.Rows)
            Rows.Add(row);

        Paging.ApplyResult(page.TotalCount, page.TotalPages);

        this.RaisePropertyChanged(nameof(HasItems));
        RaiseEmptyStateChanged();
        OnPageLoaded();

        RebuildRowSubscriptions();
    }

    protected void RebuildRowSubscriptions()
    {
        _rowSubscriptions.Clear();
        foreach (var row in Rows)
        {
            row.WhenAnyValue(r => r.IsSelected)
                .Skip(1)
                .Subscribe(isNowSelected =>
                {
                    SelectedCount += isNowSelected ? 1 : -1;
                    this.RaisePropertyChanged(nameof(IsAllSelected));
                })
                .DisposeWith(_rowSubscriptions);
        }
        SelectedCount = Rows.Count(r => r.IsSelected);
        this.RaisePropertyChanged(nameof(IsAllSelected));
    }

    /// <summary>Re-raises text properties after the UI language changed.</summary>
    protected virtual void OnCultureChanged()
    {
        this.RaisePropertyChanged(nameof(PageIndicator));
        this.RaisePropertyChanged(nameof(DeleteSelectedLabel));
    }

    private void RaiseEmptyStateChanged()
    {
        this.RaisePropertyChanged(nameof(IsEmpty));
        this.RaisePropertyChanged(nameof(IsEmptyWithFilters));
    }

    private void OnPagingChanged(object? sender, PropertyChangedEventArgs e)
    {
        this.RaisePropertyChanged(e.PropertyName);
        if (e.PropertyName is nameof(PagedQueryState.CurrentPage) or nameof(PagedQueryState.TotalPages))
            this.RaisePropertyChanged(nameof(PageIndicator));
    }

    private void OnFilterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IColumnFilter.IsActive))
            HasActiveFilters = _filters.Any(f => f.IsActive);
    }
}
