using System.Globalization;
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
        _selectedRegionFormat = regionFormat.Preference;

        SetRegionFormatCommand = ReactiveCommand.CreateFromTask<RegionFormatPreference>(
            SetRegionFormatAsync, outputScheduler: scheduler ?? RxSchedulers.MainThreadScheduler);
        SetRegionFormatCommand.ThrownExceptions
            .Subscribe(_ => RegionFormatError = T(nameof(Strings.RegionFormat_SaveFailed)));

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
            .DistinctUntilChanged()
            .Subscribe(code =>
            {
                _localizationService.SetCulture(code);
                _ = setPreferenceHandler.HandleAsync(new SetUserPreferenceCommand(UserPreferenceKeys.LANGUAGE, code));
            });
    }

    public string SelectedLanguage
    {
        get => _selectedLanguage;
        set => this.RaiseAndSetIfChanged(ref _selectedLanguage, value);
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
