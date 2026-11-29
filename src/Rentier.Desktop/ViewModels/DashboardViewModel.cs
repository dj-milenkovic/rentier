using System.Collections.ObjectModel;
using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Disposables;
using Rentier.Desktop.Extensions;
using ReactiveUI;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.ViewModels;

public sealed class DashboardViewModel : BusyViewModelBase, IActivatableViewModel
{
    public ViewModelActivator Activator { get; } = new();

    private readonly IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>> _handler;

    private bool _hasData;
    private bool _hasUpcomingDeadlines;
    private ObservableCollection<UpcomingDeadlineDto> _upcomingDeadlines = [];
    private ObservableCollection<OverdueFilingDto> _overdueFilings = [];
    private int _initCount;
    private int _filedCount;
    private int _paidCount;
    private string _totalUnpaidDisplay = string.Empty;
    private DateOnly? _lastSyncDate;

    public bool HasData
    {
        get => _hasData;
        private set => this.RaiseAndSetIfChanged(ref _hasData, value);
    }

    public bool HasUpcomingDeadlines
    {
        get => _hasUpcomingDeadlines;
        private set => this.RaiseAndSetIfChanged(ref _hasUpcomingDeadlines, value);
    }

    public ObservableCollection<UpcomingDeadlineDto> UpcomingDeadlines
    {
        get => _upcomingDeadlines;
        private set => this.RaiseAndSetIfChanged(ref _upcomingDeadlines, value);
    }

    public ObservableCollection<OverdueFilingDto> OverdueFilings
    {
        get => _overdueFilings;
        private set => this.RaiseAndSetIfChanged(ref _overdueFilings, value);
    }

    public int InitCount
    {
        get => _initCount;
        private set => this.RaiseAndSetIfChanged(ref _initCount, value);
    }

    public int FiledCount
    {
        get => _filedCount;
        private set => this.RaiseAndSetIfChanged(ref _filedCount, value);
    }

    public int PaidCount
    {
        get => _paidCount;
        private set => this.RaiseAndSetIfChanged(ref _paidCount, value);
    }

    public string TotalUnpaidDisplay
    {
        get => _totalUnpaidDisplay;
        private set => this.RaiseAndSetIfChanged(ref _totalUnpaidDisplay, value);
    }

    public string LastSyncDisplay => _lastSyncDate.HasValue
        ? _lastSyncDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        : T(nameof(Strings.Dashboard_LastSyncNever));

    public bool HasOverdueFilings => _overdueFilings.Count > 0;

    public ReactiveCommand<RxVoid, RxVoid> LoadCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> NavigateToFilingsCommand { get; }

    private readonly ILocalizationService _loc;

    /// <summary>Resolves UI text in the user's language (neutral English without DI).</summary>
    private string T(string key) => _loc[key];

    public DashboardViewModel(
        IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>> handler,
        INavigationService navigation,
        ISequencer? scheduler = null,
        ILocalizationService? localization = null)
    {
        _loc = localization ?? LocalizationService.CreateEnglish();
        _loc.CultureChanged.Subscribe(_ => this.RaisePropertyChanged(nameof(LastSyncDisplay)));
        _handler = handler;
        var outputScheduler = scheduler ?? RxSchedulers.MainThreadScheduler;

        LoadCommand = ReactiveCommand.CreateFromTask(LoadAsync, outputScheduler: outputScheduler);
        NavigateToFilingsCommand = ReactiveCommand.Create(
            () => navigation.NavigateToFilings(), outputScheduler: outputScheduler);

        this.WhenActivated((MultipleDisposable disposables) =>
        {
            // Subscribe before the first Execute so an exception thrown by the initial load is shown.
            LoadCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
            LoadCommand.Execute().Subscribe().DisposeWith(disposables);
            NavigateToFilingsCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
        });
    }

    private Task LoadAsync(CancellationToken ct) =>
        RunBusyAsync(
            async () =>
            {
                var result = await BackgroundWork.RunAsync(() => _handler.HandleAsync(new GetDashboardQuery(), ct), ct);
                if (!result.IsSuccess)
                    HasData = false;
                return result;
            },
            ApplyDashboard);

    private void ApplyDashboard(DashboardDto dto)
    {
        UpcomingDeadlines = new ObservableCollection<UpcomingDeadlineDto>(dto.UpcomingDeadlines);
        OverdueFilings = new ObservableCollection<OverdueFilingDto>(dto.OverdueFilings);
        HasUpcomingDeadlines = dto.UpcomingDeadlines.Count > 0;
        InitCount = dto.InitCount;
        FiledCount = dto.FiledCount;
        PaidCount = dto.PaidCount;
        TotalUnpaidDisplay = dto.TotalUnpaidRsd.ToString("N2", CultureInfo.InvariantCulture) + " RSD";
        _lastSyncDate = dto.LastSyncDate;
        this.RaisePropertyChanged(nameof(LastSyncDisplay));
        HasData = true;
        this.RaisePropertyChanged(nameof(HasOverdueFilings));
    }
}
