using System.Globalization;
using Avalonia.Threading;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.ViewModels;

public sealed class AppearanceSettingsViewModel : ReactiveObject
{
    private readonly IThemeService _themeService;
    private readonly ILocalizationService _localizationService;
    private readonly RegionFormatService _regionFormat;
    private readonly ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>> _setPreferenceHandler;
    private ThemePreference _selectedTheme;
    private string _selectedLanguage;
    private RegionFormatPreference _selectedRegionFormat;
    private string? _regionFormatError;
    private string? _languageError;
    private string _appliedLanguage;
    private bool _languageApplyFailed;
    private bool _languageSaveFailed;

    public static IReadOnlyList<(string Code, string DisplayName)> LanguageOptions { get; } =
    [
        ("en", "English"),
        ("sr-Latn", "Srpski"),
    ];

    public AppearanceSettingsViewModel(
        IThemeService themeService,
        ILocalizationService localizationService,
        ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>> setPreferenceHandler,
        RegionFormatService regionFormat,
        ISequencer? scheduler = null)
    {
        _themeService = themeService;
        _localizationService = localizationService;
        _regionFormat = regionFormat;
        _setPreferenceHandler = setPreferenceHandler;
        _selectedTheme = themeService.GetPreference();
        _selectedLanguage = localizationService.CurrentCultureCode;
        _appliedLanguage = _selectedLanguage;
        _selectedRegionFormat = regionFormat.Preference;

        SetRegionFormatCommand = ReactiveCommand.CreateFromTask<RegionFormatPreference>(
            SetRegionFormatAsync, outputScheduler: scheduler ?? RxSchedulers.MainThreadScheduler);
        SetRegionFormatCommand.ThrownExceptions
            .Subscribe(_ => RegionFormatError = T(nameof(Strings.RegionFormat_SaveFailed)));

        SaveLanguageCommand = ReactiveCommand.CreateFromTask<string>(
            SaveLanguageAsync, outputScheduler: scheduler ?? RxSchedulers.MainThreadScheduler);
        SaveLanguageCommand.ThrownExceptions
            .Subscribe(_ => OnLanguageSaveCompleted(succeeded: false));

        this.WhenAnyValue(x => x.SelectedRegionFormat)
            .Skip(1)
            .DistinctUntilChanged()
            .Select(preference => SetRegionFormatCommand.Execute(preference).OnErrorResumeNext(Signal.Empty<RxVoid>()))
            .Concat()
            .Subscribe();

        _localizationService.CultureChanged.Subscribe(_ =>
        {
            this.RaisePropertyChanged(nameof(RegionFormatSystemLabel));
            this.RaisePropertyChanged(nameof(RegionFormatSerbianLabel));
            this.RaisePropertyChanged(nameof(RegionFormatEnglishLabel));
        });

        this.WhenAnyValue(x => x.SelectedTheme)
            .Skip(1)
            .Subscribe(p => _themeService.SetPreference(p));

        this.WhenAnyValue(x => x.SelectedLanguage)
            .Skip(1)
            .Where(code => code != _appliedLanguage)
            .Select(ApplyThenSave)
            .Concat()
            .Subscribe();
    }

    /// <summary>Saves a Language choice that is already applied; set by <see cref="SelectedLanguage"/>. Never applies.</summary>
    public ReactiveCommand<string, RxVoid> SaveLanguageCommand { get; }

    /// <summary>Set when the choice could not be applied (the previous language stays), or else when it could not be saved (it still applies until the app closes).</summary>
    public string? LanguageError
    {
        get => _languageError;
        private set => this.RaiseAndSetIfChanged(ref _languageError, value);
    }

    public string SelectedLanguage
    {
        get => _selectedLanguage;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedLanguage, value);
            this.RaisePropertyChanged(nameof(IsEnglish));
            this.RaisePropertyChanged(nameof(IsSrLatn));
        }
    }

    public ThemePreference SelectedTheme
    {
        get => _selectedTheme;
        set => this.RaiseAndSetIfChanged(ref _selectedTheme, value);
    }

    public bool IsSystem
    {
        get => SelectedTheme == ThemePreference.System;
        set { if (value) SelectedTheme = ThemePreference.System; }
    }

    public bool IsLight
    {
        get => SelectedTheme == ThemePreference.Light;
        set { if (value) SelectedTheme = ThemePreference.Light; }
    }

    public bool IsDark
    {
        get => SelectedTheme == ThemePreference.Dark;
        set { if (value) SelectedTheme = ThemePreference.Dark; }
    }

    public bool IsEnglish
    {
        get => SelectedLanguage == "en";
        set { if (value) SelectedLanguage = "en"; }
    }

    public bool IsSrLatn
    {
        get => SelectedLanguage == "sr-Latn";
        set { if (value) SelectedLanguage = "sr-Latn"; }
    }

    /// <summary>Applies and saves a Region format choice; set by <see cref="SelectedRegionFormat"/>.</summary>
    public ReactiveCommand<RegionFormatPreference, RxVoid> SetRegionFormatCommand { get; }

    public RegionFormatPreference SelectedRegionFormat
    {
        get => _selectedRegionFormat;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedRegionFormat, value);
            this.RaisePropertyChanged(nameof(IsRegionFormatSystem));
            this.RaisePropertyChanged(nameof(IsRegionFormatSerbian));
            this.RaisePropertyChanged(nameof(IsRegionFormatEnglish));
        }
    }

    public bool IsRegionFormatSystem
    {
        get => SelectedRegionFormat == RegionFormatPreference.System;
        set { if (value) SelectedRegionFormat = RegionFormatPreference.System; }
    }

    public bool IsRegionFormatSerbian
    {
        get => SelectedRegionFormat == RegionFormatPreference.Serbian;
        set { if (value) SelectedRegionFormat = RegionFormatPreference.Serbian; }
    }

    public bool IsRegionFormatEnglish
    {
        get => SelectedRegionFormat == RegionFormatPreference.English;
        set { if (value) SelectedRegionFormat = RegionFormatPreference.English; }
    }

    /// <summary>"System (1.234,56)": the example is the operating system's format, whatever is applied.</summary>
    public string RegionFormatSystemLabel => Label(nameof(Strings.RegionFormat_System), RegionFormatPreference.System);

    public string RegionFormatSerbianLabel => Label(nameof(Strings.RegionFormat_Serbian), RegionFormatPreference.Serbian);

    public string RegionFormatEnglishLabel => Label(nameof(Strings.RegionFormat_English), RegionFormatPreference.English);

    /// <summary>Set when the choice could not be saved: it still applies until the app closes.</summary>
    public string? RegionFormatError
    {
        get => _regionFormatError;
        private set => this.RaiseAndSetIfChanged(ref _regionFormatError, value);
    }

    private string T(string key) => _localizationService[key];

    private string Label(string key, RegionFormatPreference preference) =>
        string.Format(CultureInfo.InvariantCulture, T(key), _regionFormat.NumberExample(preference), _regionFormat.DateExample(preference));

    private IObservable<RxVoid> ApplyThenSave(string code) =>
        TryApplyLanguage(code)
            ? SaveLanguageCommand.Execute(code).OnErrorResumeNext(Signal.Empty<RxVoid>())
            : Signal.Empty<RxVoid>();

    private bool TryApplyLanguage(string code)
    {
        if (TrySetCulture(code))
        {
            _appliedLanguage = code;
            _languageApplyFailed = false;
            UpdateLanguageError();
            return true;
        }

        _ = TrySetCulture(_appliedLanguage);
        _languageApplyFailed = true;
        UpdateLanguageError();
        Dispatcher.UIThread.Post(RevertSelection);
        return false;
    }

    /// <summary>Returns false when the culture could not be set; never throws.</summary>
    private bool TrySetCulture(string code)
    {
        try
        {
            _localizationService.SetCulture(code);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void RevertSelection() => SelectedLanguage = _appliedLanguage;

    private async Task SaveLanguageAsync(string code, CancellationToken ct)
    {
        var command = new SetUserPreferenceCommand(UserPreferenceKeys.LANGUAGE, code);
        var result = await BackgroundWork.RunAsync(() => _setPreferenceHandler.HandleAsync(command, ct), ct);

        OnLanguageSaveCompleted(result.IsSuccess);
    }

    private void OnLanguageSaveCompleted(bool succeeded)
    {
        _languageSaveFailed = !succeeded;
        UpdateLanguageError();
    }

    private void UpdateLanguageError() =>
        LanguageError = (_languageApplyFailed, _languageSaveFailed) switch
        {
            (true, _) => T(nameof(Strings.Language_ApplyFailed)),
            (false, true) => T(nameof(Strings.Language_SaveFailed)),
            _ => null,
        };

    private async Task SetRegionFormatAsync(RegionFormatPreference preference, CancellationToken ct)
    {
        RegionFormatError = null;

        _regionFormat.Apply(preference);

        var command = new SetUserPreferenceCommand(UserPreferenceKeys.REGION_FORMAT, RegionFormatService.ToCode(preference));
        var result = await BackgroundWork.RunAsync(() => _setPreferenceHandler.HandleAsync(command, ct), ct);

        if (!result.IsSuccess)
            RegionFormatError = T(nameof(Strings.RegionFormat_SaveFailed));
    }
}
