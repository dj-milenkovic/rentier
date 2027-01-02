using Rentier.Desktop.Services;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.Primitives.Disposables;
using Rentier.Desktop.Extensions;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Resources;

namespace Rentier.Desktop.ViewModels;

public sealed class ProfileSettingsViewModel : BusyViewModelBase, IActivatableViewModel
{
    public ViewModelActivator Activator { get; } = new();
    private readonly ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>> _saveHandler;
    private readonly IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> _getHandler;

    private string _jmbg = string.Empty;
    private string _fullName = string.Empty;
    private string _address = string.Empty;
    private string _opstinaCode = string.Empty;
    private string _phoneNumber = string.Empty;
    private string _email = string.Empty;
    private string? _successMessage;
    private bool _isLoaded;
    private bool _hasLoadFailed;

    public string Jmbg
    {
        get => _jmbg;
        set => this.RaiseAndSetIfChanged(ref _jmbg, value);
    }

    public string FullName
    {
        get => _fullName;
        set => this.RaiseAndSetIfChanged(ref _fullName, value);
    }

    public string Address
    {
        get => _address;
        set => this.RaiseAndSetIfChanged(ref _address, value);
    }

    public string OpstinaCode
    {
        get => _opstinaCode;
        set => this.RaiseAndSetIfChanged(ref _opstinaCode, value);
    }

    public string PhoneNumber
    {
        get => _phoneNumber;
        set => this.RaiseAndSetIfChanged(ref _phoneNumber, value);
    }

    public string Email
    {
        get => _email;
        set => this.RaiseAndSetIfChanged(ref _email, value);
    }

    public string? SuccessMessage
    {
        get => _successMessage;
        private set => this.RaiseAndSetIfChanged(ref _successMessage, value);
    }

    /// <summary>True only after a load succeeded; Save is disabled otherwise.</summary>
    public bool IsLoaded
    {
        get => _isLoaded;
        private set => this.RaiseAndSetIfChanged(ref _isLoaded, value);
    }

    /// <summary>True after a load that did not succeed, until the next load starts.</summary>
    public bool HasLoadFailed
    {
        get => _hasLoadFailed;
        private set => this.RaiseAndSetIfChanged(ref _hasLoadFailed, value);
    }

    /// <summary>Returns a validation error when JMBG is non-empty but not exactly 13 digits.</summary>
    public string? JmbgValidationMessage =>
        !string.IsNullOrEmpty(Jmbg) && (Jmbg.Length != 13 || !Jmbg.All(char.IsDigit))
            ? T(nameof(Strings.Profile_JmbgValidation_Error))
            : null;

    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }

    private readonly ILocalizationService _loc;

    /// <summary>Resolves UI text in the user's language (neutral English without DI).</summary>
    private string T(string key) => _loc[key];

    public ProfileSettingsViewModel(
        ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>> saveHandler,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> getHandler,
        ILocalizationService? localization = null)
    {
        _loc = localization ?? LocalizationService.CreateEnglish();
        _saveHandler = saveHandler;
        _getHandler = getHandler;

        var canSave = this.WhenAnyValue(
                x => x.Jmbg,
                x => x.FullName,
                x => x.Address,
                x => x.OpstinaCode,
                x => x.IsLoading,
                x => x.IsLoaded,
                (jmbg, fullName, address, opstina, loading, loaded) =>
                    !loading && loaded &&
                    !string.IsNullOrWhiteSpace(jmbg) && jmbg.Length == 13 && jmbg.All(char.IsDigit) &&
                    !string.IsNullOrWhiteSpace(fullName) &&
                    !string.IsNullOrWhiteSpace(address) &&
                    !string.IsNullOrWhiteSpace(opstina))
            .DistinctUntilChanged();

        SaveCommand = ReactiveCommand.CreateFromTask(ExecuteSaveAsync, canSave);

        this.WhenAnyValue(x => x.Jmbg)
            .Subscribe(_ => this.RaisePropertyChanged(nameof(JmbgValidationMessage)));

        this.WhenAnyValue(x => x.Jmbg, x => x.FullName, x => x.Address, x => x.OpstinaCode, x => x.PhoneNumber)
            .Skip(1)
            .Subscribe(_ => SuccessMessage = null);

        this.WhenActivated((MultipleDisposable disposables) =>
        {
            Signal.FromAsync(async ct => { await LoadAsync(ct); return RxVoid.Default; })
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe()
                .DisposeWith(disposables);
            SaveCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
        });
    }

    protected override void OnBusyStarting() => SuccessMessage = null;

    private Task ExecuteSaveAsync() =>
        RunBusyAsync(
            () => _saveHandler.HandleAsync(new SaveTaxpayerProfileCommand(
                Jmbg,
                FullName,
                Address,
                OpstinaCode,
                string.IsNullOrWhiteSpace(PhoneNumber) ? null : PhoneNumber,
                string.IsNullOrWhiteSpace(Email) ? null : Email)),
            _ => SuccessMessage = T(nameof(Strings.Profile_Saved_Confirmation)));

    public async Task LoadAsync(CancellationToken ct = default)
    {
        IsLoaded = false;
        HasLoadFailed = false;
        await RunBusyAsync(
            () => _getHandler.HandleAsync(new GetTaxpayerProfileQuery(), ct),
            profile =>
            {
                IsLoaded = true;
                if (profile is not { } dto)
                    return;

                Jmbg = dto.Jmbg;
                FullName = dto.FullName;
                Address = dto.Address;
                OpstinaCode = dto.OpstinaCode;
                PhoneNumber = dto.PhoneNumber ?? string.Empty;
                Email = dto.Email ?? string.Empty;
            });
        HasLoadFailed = !IsLoaded;
    }
}
