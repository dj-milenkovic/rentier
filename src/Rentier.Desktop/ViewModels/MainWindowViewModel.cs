using System.Globalization;
using Avalonia.Threading;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.Primitives.Disposables;
using Rentier.Desktop.Extensions;
using ReactiveUI;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.ReleaseNotes;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.ViewModels;

public sealed class MainWindowViewModel : ReactiveObject, IActivatableViewModel
{
    public ViewModelActivator Activator { get; } = new();

    private ReactiveObject _currentViewModel;
    private NavigationEntry? _selectedEntry;
    private NavigationEntry? _lastContentEntry;

    public IReadOnlyList<NavigationEntry> NavigationEntries { get; }

    public ReactiveObject CurrentViewModel
    {
        get => _currentViewModel;
        set => this.RaiseAndSetIfChanged(ref _currentViewModel, value);
    }

    public NavigationEntry? SelectedEntry
    {
        get => _selectedEntry;
        set => this.RaiseAndSetIfChanged(ref _selectedEntry, value);
    }

    /// <summary>Fixed for the process lifetime — set once from <see cref="IAppVersionService"/>.</summary>
    public string AppVersionText { get; }

    private UpdateState _currentUpdateState = UpdateState.Idle;
    private string? _availableVersion;
    private int _downloadProgress;
    private string? _updateErrorCode;

    public UpdateState CurrentUpdateState
    {
        get => _currentUpdateState;
        private set
        {
            this.RaiseAndSetIfChanged(ref _currentUpdateState, value);
            this.RaisePropertyChanged(nameof(UpdateBarVisible));
            this.RaisePropertyChanged(nameof(CanShowUpdateReleaseNotes));
            this.RaisePropertyChanged(nameof(IsUpdateAvailableState));
            this.RaisePropertyChanged(nameof(IsDownloadingState));
            this.RaisePropertyChanged(nameof(IsDownloadedState));
            this.RaisePropertyChanged(nameof(IsErrorState));
        }
    }

    public string? AvailableVersion
    {
        get => _availableVersion;
        private set
        {
            this.RaiseAndSetIfChanged(ref _availableVersion, value);
            this.RaisePropertyChanged(nameof(UpdateAvailableText));
        }
    }

    public int DownloadProgress
    {
        get => _downloadProgress;
        private set
        {
            this.RaiseAndSetIfChanged(ref _downloadProgress, value);
            this.RaisePropertyChanged(nameof(DownloadingText));
        }
    }

    /// <summary>
    /// Localized reason for the last update failure, chosen by error code. Never the service's
    /// <see cref="Error.Message"/>: that is English-only and may quote an exception (URLs, paths).
    /// </summary>
    public string? UpdateErrorMessage => _updateErrorCode switch
    {
        null => null,
        ErrorCodes.UPDATE_NOT_INSTALLED => _localizationService["Update_Error_NotInstalled"],
        ErrorCodes.UPDATE_NO_PENDING => _localizationService["Update_Error_NoPending"],
        ErrorCodes.UPDATE_DOWNLOAD_FAILED => _localizationService["Update_Error_DownloadFailed"],
        ErrorCodes.UPDATE_DOWNLOAD_CANCELLED => _localizationService["Update_Error_DownloadCancelled"],
        ErrorCodes.UPDATE_APPLY_FAILED => _localizationService["Update_Error_ApplyFailed"],
        _ => _localizationService["Update_Error_Unknown"],
    };

    public string UpdateAvailableText =>
        string.Format(CultureInfo.CurrentCulture, _localizationService["Update_Available_Message"], AvailableVersion);

    public string DownloadingText =>
        string.Format(CultureInfo.CurrentCulture, _localizationService["Update_Downloading_Message"], DownloadProgress);

    public string UpdateFailedText =>
        string.Format(CultureInfo.CurrentCulture, _localizationService["Update_Error_Message"], UpdateErrorMessage);

    public bool UpdateBarVisible =>
        _currentUpdateState is UpdateState.UpdateAvailable
                            or UpdateState.Downloading
                            or UpdateState.Downloaded
                            or UpdateState.Error;

    public bool IsUpdateAvailableState => _currentUpdateState == UpdateState.UpdateAvailable;
    public bool IsDownloadingState => _currentUpdateState == UpdateState.Downloading;
    public bool IsDownloadedState => _currentUpdateState == UpdateState.Downloaded;
    public bool IsErrorState => _currentUpdateState == UpdateState.Error;

    private IReadOnlyList<ReleaseNotesEntry> _updateReleaseNotes = [];

    /// <summary>
    /// Notes for every version between the installed one and the available update, newest first.
    /// Empty when the update carries none.
    /// </summary>
    public IReadOnlyList<ReleaseNotesEntry> UpdateReleaseNotes
    {
        get => _updateReleaseNotes;
        private set
        {
            this.RaiseAndSetIfChanged(ref _updateReleaseNotes, value);
            this.RaisePropertyChanged(nameof(CanShowUpdateReleaseNotes));
        }
    }

    /// <summary>The update bar's "What's new" button: shown while an update is offered or on its way.</summary>
    public bool CanShowUpdateReleaseNotes =>
        _updateReleaseNotes.Count > 0
        && _currentUpdateState is UpdateState.UpdateAvailable or UpdateState.Downloading or UpdateState.Downloaded;

    private readonly StrayDataFolder _strayDataFolder;
    private bool _strayDataFolderDismissed;

    public bool StrayDataFolderWarningVisible =>
        _strayDataFolder.StrayPath is not null && !_strayDataFolderDismissed;

    public string StrayDataFolderWarningText => string.Format(
        CultureInfo.CurrentCulture, _localizationService["StrayData_Warning_Message"],
        _strayDataFolder.StrayPath, _strayDataFolder.DataPath);

    public string StrayDataFolderDismissText => _localizationService["Update_Dismiss_Button"];

    /// <summary>Hides the old-data warning until the next start.</summary>
    public ReactiveCommand<RxVoid, RxVoid> DismissStrayDataFolderWarningCommand { get; }

    public ReactiveCommand<RxVoid, RxVoid> CheckForUpdateCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> DismissUpdateCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> BeginUpdateCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> RestartNowCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> DismissRestartCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> RetryDownloadCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ShowUpdateReleaseNotesCommand { get; }

    private readonly IUpdateService _updateService;
    private readonly IReleaseNotesDialogService _releaseNotesDialog;
    private readonly ILocalizationService _localizationService;
    private readonly ISequencer _outputScheduler;
    private readonly Func<ManualFilingViewModel> _createManualFiling;

    public MainWindowViewModel(
        ShellNavigation navigation,
        ILocalizationService localizationService,
        IUpdateService updateService,
        IAppVersionService appVersionService,
        INavigationRequestSource navigationRequests,
        IReleaseNotesDialogService releaseNotesDialog,
        ISequencer? outputScheduler = null,
        StrayDataFolder? strayDataFolder = null)
    {
        _strayDataFolder = strayDataFolder ?? StrayDataFolder.None;
        _updateService = updateService;
        _releaseNotesDialog = releaseNotesDialog;
        _localizationService = localizationService;
        _outputScheduler = outputScheduler ?? RxSchedulers.MainThreadScheduler;
        AppVersionText = appVersionService.DisplayVersion;

        var canCheck = this.WhenAnyValue(x => x.CurrentUpdateState)
            .Select(s => s == UpdateState.Idle);

        var canDismiss = this.WhenAnyValue(x => x.CurrentUpdateState)
            .Select(s => s == UpdateState.UpdateAvailable || s == UpdateState.Error);

        var canBeginUpdate = this.WhenAnyValue(x => x.CurrentUpdateState)
            .Select(s => s == UpdateState.UpdateAvailable);

        var canRestart = this.WhenAnyValue(x => x.CurrentUpdateState)
            .Select(s => s == UpdateState.Downloaded);

        var canDismissRestart = this.WhenAnyValue(x => x.CurrentUpdateState)
            .Select(s => s == UpdateState.Downloaded);

        var canRetry = this.WhenAnyValue(x => x.CurrentUpdateState)
            .Select(s => s == UpdateState.Error);

        CheckForUpdateCommand = ReactiveCommand.CreateFromTask(
            RunCheckForUpdateAsync, canCheck, outputScheduler: _outputScheduler);

        DismissUpdateCommand = ReactiveCommand.CreateFromTask(
            OnDismissUpdateAsync,
            canDismiss, outputScheduler: _outputScheduler);

        BeginUpdateCommand = ReactiveCommand.CreateFromTask(
            RunDownloadUpdateAsync, canBeginUpdate, outputScheduler: _outputScheduler);

        RestartNowCommand = ReactiveCommand.Create(
            RestartNow, canRestart, outputScheduler: _outputScheduler);

        DismissRestartCommand = ReactiveCommand.CreateFromTask(
            OnDismissRestartAsync,
            canDismissRestart, outputScheduler: _outputScheduler);

        RetryDownloadCommand = ReactiveCommand.CreateFromTask(
            RunDownloadUpdateAsync, canRetry, outputScheduler: _outputScheduler);

        var canShowNotes = this.WhenAnyValue(x => x.CanShowUpdateReleaseNotes);
        ShowUpdateReleaseNotesCommand = ReactiveCommand.CreateFromTask(
            ShowUpdateReleaseNotesAsync, canShowNotes, outputScheduler: _outputScheduler);

        DismissStrayDataFolderWarningCommand = ReactiveCommand.Create(
            DismissStrayDataFolderWarning, outputScheduler: _outputScheduler);

        NavigationEntries = navigation.Entries;
        _createManualFiling = navigation.CreateManualFiling;

        _selectedEntry = NavigationEntries[0];
        _currentViewModel = NavigationEntries[0].ViewModel!;
        _lastContentEntry = NavigationEntries[0];
        NavigationEntries[0].IsActive = true;

        navigationRequests.NavigationRequested += OnNavigationRequested;

        this.WhenActivated(RegisterActivation);
    }

    private void OnNavigationRequested(NavigationRequest request)
    {
        switch (request.Target)
        {
            case NavigationTarget.Filings:
                var filingsEntry = NavigationEntries.FirstOrDefault(e => e.ViewModel is FilingsViewModel);
                if (filingsEntry?.ViewModel is not FilingsViewModel filingsVm)
                    return;
                filingsVm.ReportIdFilter = request.ReportId;
                SelectedEntry = filingsEntry;
                break;

            case NavigationTarget.ManualFiling:
                var manualVm = _createManualFiling();
                SelectedEntry = new NavigationEntry(string.Empty, manualVm, IsVisible: false);
                break;
        }
    }

    private void DismissStrayDataFolderWarning()
    {
        _strayDataFolderDismissed = true;
        this.RaisePropertyChanged(nameof(StrayDataFolderWarningVisible));
    }

    private async Task OnDismissUpdateAsync()
    {
        CurrentUpdateState = UpdateState.Dismissed;
        await Task.CompletedTask;
    }

    private async Task OnDismissRestartAsync()
    {
        CurrentUpdateState = UpdateState.Idle;
        await Task.CompletedTask;
    }

    private void RestartNow()
    {
        var result = _updateService.ApplyUpdateAndRestart();
        if (!result.IsSuccess)
            ShowUpdateError(result.Error);
    }

    private void ShowUpdateError(Error error)
    {
        _updateErrorCode = error.Code;
        this.RaisePropertyChanged(nameof(UpdateErrorMessage));
        this.RaisePropertyChanged(nameof(UpdateFailedText));
        CurrentUpdateState = UpdateState.Error;
    }

    private void RegisterActivation(MultipleDisposable disposables)
    {
        this.WhenAnyValue(x => x.SelectedEntry)
            .Subscribe(entry =>
            {
                if (entry is null) return;

                if (entry.IsGroup)
                {
                    entry.ToggleExpanded();
                }
                else if (entry.ViewModel is not null)
                {
                    if (_lastContentEntry is not null)
                        _lastContentEntry.IsActive = false;
                    entry.IsActive = true;
                    _lastContentEntry = entry;
                    CurrentViewModel = entry.ViewModel;
                }

                Dispatcher.UIThread.Post(() => SelectedEntry = null);
            })
            .DisposeWith(disposables);

        _localizationService.CultureChanged
            .ObserveOn(_outputScheduler)
            .Subscribe(_ =>
            {
                UpdateNavigationLabels(_localizationService);
                this.RaisePropertyChanged(nameof(UpdateAvailableText));
                this.RaisePropertyChanged(nameof(DownloadingText));
                this.RaisePropertyChanged(nameof(UpdateErrorMessage));
                this.RaisePropertyChanged(nameof(UpdateFailedText));
                this.RaisePropertyChanged(nameof(StrayDataFolderWarningText));
                this.RaisePropertyChanged(nameof(StrayDataFolderDismissText));
            })
            .DisposeWith(disposables);

        if (CurrentUpdateState == UpdateState.Idle)
            CheckForUpdateCommand.Execute().Subscribe().DisposeWith(disposables);
    }

    private async Task RunCheckForUpdateAsync()
    {
        CurrentUpdateState = UpdateState.Checking;
        var result = await _updateService.CheckForUpdatesAsync();
        if (result.IsUpdateAvailable)
        {
            AvailableVersion = result.TargetVersion;
            UpdateReleaseNotes = result.Notes;
            CurrentUpdateState = UpdateState.UpdateAvailable;
        }
        else
        {
            CurrentUpdateState = UpdateState.Idle;
        }
    }

    private async Task ShowUpdateReleaseNotesAsync()
    {
        var culture = _localizationService.CurrentCultureCode;
        var notes = ReleaseNoteCards.From(UpdateReleaseNotes.Select(e => e.ToDto(culture)), _localizationService);
        var subheader = string.Format(
            CultureInfo.CurrentCulture, _localizationService["ReleaseNotesDialog_Subheader"], AppVersionText, $"v{AvailableVersion}");

        var updateNow = await _releaseNotesDialog.ShowAsync(
            new ReleaseNotesDialogRequest(subheader, notes, OfferUpdate: IsUpdateAvailableState));

        if (updateNow && IsUpdateAvailableState)
            BeginUpdateCommand.Execute().Subscribe();
    }

    private async Task RunDownloadUpdateAsync()
    {
        CurrentUpdateState = UpdateState.Downloading;
        var result = await _updateService.DownloadUpdateAsync(
            progress => RxSchedulers.MainThreadScheduler.Schedule(
                () => DownloadProgress = progress));

        if (result.IsSuccess)
            CurrentUpdateState = UpdateState.Downloaded;
        else
            ShowUpdateError(result.Error);
    }

    private void UpdateNavigationLabels(ILocalizationService loc)
    {
        foreach (var entry in NavigationEntries.Where(e => e.LabelKey is not null))
            entry.Label = loc[entry.LabelKey!];
    }
}
