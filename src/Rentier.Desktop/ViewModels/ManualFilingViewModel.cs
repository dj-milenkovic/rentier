using System.Globalization;
using Microsoft.Extensions.Logging;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;
using ReactiveUI.Primitives.Disposables;
using Rentier.Desktop.Extensions;
using Rentier.Desktop.Logging;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Domain.Enums;

namespace Rentier.Desktop.ViewModels;

public sealed class ManualFilingViewModel : BusyViewModelBase, IActivatableViewModel
{
    public ViewModelActivator Activator { get; } = new();

    public static IReadOnlyList<string> AvailableCurrencies => NbsCurrencies.All;

    private IncomeType _selectedIncomeType = IncomeType.Dividend;
    private string _ticker = "";
    private DateTimeOffset? _incomeDate = null;
    private string _selectedCurrency = "USD";
    private string _grossAmountText = "";
    private string _netReceivedText = "";
    private string _paymentNotesText = PpOpoDefaults.DEFAULT_PAYMENT_NOTES;
    private ManualFilingPreviewDto? _preview = null;
    private bool _hasNoProfile = false;
    private bool _hasProfileLoadFailed = false;
    private bool _isProfileLoaded = false;
    private bool _isDirty = false;
    private Guid? _taxpayerProfileId = null;

    private readonly ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>> _calculateHandler;
    private readonly ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>> _createHandler;
    private readonly IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> _profileQueryHandler;
    private readonly IConfirmationService _confirmation;
    private readonly INavigationService _navigation;
    private readonly ILogger<ManualFilingViewModel> _logger;

    public IncomeType SelectedIncomeType
    {
        get => _selectedIncomeType;
        set
        {
            this.RaiseAndSetIfChanged(ref _selectedIncomeType, value);
            this.RaisePropertyChanged(nameof(IsDividend));
            this.RaisePropertyChanged(nameof(IsInterest));
        }
    }

    public string Ticker
    {
        get => _ticker;
        set => this.RaiseAndSetIfChanged(ref _ticker, value);
    }

    public DateTimeOffset? IncomeDate
    {
        get => _incomeDate;
        set => this.RaiseAndSetIfChanged(ref _incomeDate, value);
    }

    /// <summary>
    /// Upper bound for the income-date picker: the end of the current year. The picker can only
    /// cap the year, so a later day this year is still rejected by the handler (DATE_IN_FUTURE).
    /// </summary>
    public DateTimeOffset IncomeDateMaxYear { get; }

    public string SelectedCurrency
    {
        get => _selectedCurrency;
        set => this.RaiseAndSetIfChanged(ref _selectedCurrency, value);
    }

    public string GrossAmountText
    {
        get => _grossAmountText;
        set
        {
            this.RaiseAndSetIfChanged(ref _grossAmountText, value);
            this.RaisePropertyChanged(nameof(GrossAmountError));
        }
    }

    public string NetReceivedText
    {
        get => _netReceivedText;
        set
        {
            this.RaiseAndSetIfChanged(ref _netReceivedText, value);
            this.RaisePropertyChanged(nameof(NetReceivedError));
        }
    }

    /// <summary>
    /// The format amounts and dates are shown and typed in on this page: the one given to the
    /// constructor, else the current culture when the page opens (the OS regional format, or the
    /// app's Region format setting). Captured once so the parser, the placeholder and the error
    /// example always agree.
    /// </summary>
    private CultureInfo PageCulture => _pageCulture;

    /// <summary>Shown under the gross field when its text is not an amount in <see cref="PageCulture"/>; null otherwise.</summary>
    public string? GrossAmountError => FormatError(AmountInput.Parse(GrossAmountText, PageCulture));

    /// <summary>Shown under the net field when its text is not an amount in <see cref="PageCulture"/>; null otherwise.</summary>
    public string? NetReceivedError => FormatError(AmountInput.Parse(NetReceivedText, PageCulture));

    /// <summary>Placeholder for both amount fields, showing an example in the user's number format.</summary>
    public string AmountPlaceholder =>
        string.Format(CultureInfo.InvariantCulture, T(nameof(Strings.ManualFiling_Amount_Placeholder)), AmountInput.Example(PageCulture));

    private string? FormatError(AmountParse parse) => parse switch
    {
        { IsAmbiguous: true } => string.Format(CultureInfo.InvariantCulture, T(nameof(Strings.ManualFiling_Error_AmountAmbiguous)),
            AmountInput.WholeNumberText(parse.Value, PageCulture), AmountInput.DecimalReadingText(parse.Value, PageCulture)),
        { IsInvalid: true } => string.Format(CultureInfo.InvariantCulture, T(nameof(Strings.ManualFiling_Error_AmountFormat)), AmountInput.Example(PageCulture)),
        _ => null,
    };

    /// <summary>
    /// Free-text payment notes stored on the filing and exported into PP-OPO field 3.3 ("Ostalo").
    /// Pre-filled with <see cref="PpOpoDefaults.DEFAULT_PAYMENT_NOTES"/>.
    /// </summary>
    public string PaymentNotesText
    {
        get => _paymentNotesText;
        set
        {
            if (_paymentNotesText == value) return;
            this.RaiseAndSetIfChanged(ref _paymentNotesText, value);
            IsDirty = true;
        }
    }

    public ManualFilingPreviewDto? Preview
    {
        get => _preview;
        private set
        {
            this.RaiseAndSetIfChanged(ref _preview, value);
            this.RaisePropertyChanged(nameof(RateSourceDisplay));
        }
    }

    protected override void OnErrorMessageChanged() => this.RaisePropertyChanged(nameof(HasActualError));

    /// <summary>True when no taxpayer profile is configured; shown as an informational callout.</summary>
    public bool HasNoProfile
    {
        get => _hasNoProfile;
        private set => this.RaiseAndSetIfChanged(ref _hasNoProfile, value);
    }

    /// <summary>
    /// True when the taxpayer profile could not be loaded; the filing cannot be saved. Unlike
    /// <see cref="BusyViewModelBase.ErrorMessage"/>, a later Calculate does not clear it.
    /// </summary>
    public bool HasProfileLoadFailed
    {
        get => _hasProfileLoadFailed;
        private set => this.RaiseAndSetIfChanged(ref _hasProfileLoadFailed, value);
    }

    /// <summary>True once the taxpayer profile the filing is saved under is known; Save requires it.</summary>
    public bool IsProfileLoaded
    {
        get => _isProfileLoaded;
        private set => this.RaiseAndSetIfChanged(ref _isProfileLoaded, value);
    }

    /// <summary>True when a Calculate, Save or Cancel error is shown, whether or not a profile exists.</summary>
    public bool HasActualError => ErrorMessage != null;

    /// <summary>True once the user has modified any input field.</summary>
    public bool IsDirty
    {
        get => _isDirty;
        private set => this.RaiseAndSetIfChanged(ref _isDirty, value);
    }

    /// <summary>Formatted exchange rate source string combining type (Exact/Fallback) and date.</summary>
    public string? RateSourceDisplay
    {
        get
        {
            if (Preview is null) return null;

            var dateText = DateDisplay.Format(Preview.ExchangeRateSourceDate, PageCulture);
            return Preview.ExchangeRateSourceType switch
            {
                ExchangeRateSourceType.Exact => string.Format(CultureInfo.CurrentCulture, T(nameof(Strings.ManualFiling_RateSource_Exact)), dateText),
                _ => string.Format(CultureInfo.CurrentCulture, T(nameof(Strings.ManualFiling_RateSource_Fallback)), dateText),
            };
        }
    }

    public bool IsDividend
    {
        get => SelectedIncomeType == IncomeType.Dividend;
        set { if (value) SelectedIncomeType = IncomeType.Dividend; }
    }

    public bool IsInterest
    {
        get => SelectedIncomeType == IncomeType.Interest;
        set { if (value) SelectedIncomeType = IncomeType.Interest; }
    }

    public ReactiveCommand<RxVoid, RxVoid> CalculateCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearErrorCommand { get; }

    private readonly ILocalizationService _loc;
    private readonly CultureInfo _pageCulture;

    /// <summary>Resolves UI text in the user's language (neutral English without DI).</summary>
    private string T(string key) => _loc[key];

    public ManualFilingViewModel(
        ManualFilingHandlers handlers,
        ManualFilingServices services,
        ISequencer? scheduler = null,
        ILocalizationService? localization = null,
        TimeProvider? timeProvider = null,
        CultureInfo? culture = null)
    {
        _loc = localization ?? LocalizationService.CreateEnglish();
        _pageCulture = culture ?? CultureInfo.CurrentCulture;
        var today = (timeProvider ?? TimeProvider.System).GetLocalToday();
        IncomeDateMaxYear = new DateTimeOffset(today.Year, 12, 31, 0, 0, 0, TimeSpan.Zero);
        _calculateHandler = handlers.Calculate;
        _createHandler = handlers.Create;
        _profileQueryHandler = handlers.GetProfile;
        _confirmation = services.Confirmation;
        _navigation = services.Navigation;
        _logger = services.Logger;
        scheduler ??= RxSchedulers.MainThreadScheduler;

        var canCalculate = this.WhenAnyValue(
            x => x.Ticker,
            x => x.GrossAmountText,
            x => x.NetReceivedText,
            x => x.IncomeDate,
            x => x.IsLoading,
            (ticker, grossText, netText, date, loading) =>
                !string.IsNullOrWhiteSpace(ticker) &&
                AmountInput.Parse(grossText, PageCulture) is { IsValid: true, Value: > 0 } &&
                !AmountInput.Parse(netText, PageCulture).IsInvalid &&
                date != null &&
                !loading);

        var canSave = this.WhenAnyValue(
            x => x.Preview,
            x => x.IsLoading,
            x => x.IsProfileLoaded,
            (preview, loading, profileLoaded) => preview != null && !loading && profileLoaded);

        CalculateCommand = ReactiveCommand.CreateFromTask(
            CalculateAsync,
            canCalculate,
            outputScheduler: scheduler);

        SaveCommand = ReactiveCommand.CreateFromTask(
            SaveAsync,
            canSave,
            outputScheduler: scheduler);

        CancelCommand = ReactiveCommand.CreateFromTask(CancelAsync, outputScheduler: scheduler);

        ClearErrorCommand = ReactiveCommand.Create(
            () => { ErrorMessage = null; },
            outputScheduler: scheduler);

        this.WhenActivated((MultipleDisposable disposables) =>
        {
            Signal.FromAsync(async ct => { await LoadProfileAsync(ct); return RxVoid.Default; })
                .ObserveOn(RxSchedulers.MainThreadScheduler)
                .Subscribe()
                .DisposeWith(disposables);
            CalculateCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
            SaveCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
            CancelCommand.ThrownExceptions
                .Subscribe(ex => ErrorMessage = ex.Message)
                .DisposeWith(disposables);
            _loc.CultureChanged
                .Subscribe(_ =>
                {
                    this.RaisePropertyChanged(nameof(AmountPlaceholder));
                    this.RaisePropertyChanged(nameof(GrossAmountError));
                    this.RaisePropertyChanged(nameof(NetReceivedError));
                })
                .DisposeWith(disposables);
        });

        this.WhenAnyValue(
                x => x.Ticker,
                x => x.IncomeDate,
                x => x.SelectedCurrency,
                x => x.GrossAmountText,
                x => x.NetReceivedText,
                x => x.SelectedIncomeType)
            .Skip(1)
            .Subscribe(_ => { Preview = null; IsDirty = true; });
    }

    private async Task LoadProfileAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await BackgroundWork.RunAsync(
                () => _profileQueryHandler.HandleAsync(new GetTaxpayerProfileQuery(), ct), ct);
            if (!result.IsSuccess)
            {
                _logger.ManualFilingProfileQueryFailed(result.Error.Code);
                HasProfileLoadFailed = true;
            }
            else if (result.Value is null)
            {
                HasNoProfile = true;
            }
            else
            {
                _taxpayerProfileId = result.Value.Id;
                IsProfileLoaded = true;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.ManualFilingProfileLoadCrashed(ex.GetType().FullName ?? ex.GetType().Name);
            HasProfileLoadFailed = true;
        }
    }

    protected override string ErrorText(Error error) => SaveErrorText.For(error, _loc) ?? error.Message;

    private async Task CancelAsync()
    {
        if (IsDirty)
        {
            var confirmed = await _confirmation.ConfirmAsync(new ConfirmationRequest(
                T(nameof(Strings.ManualFiling_Cancel_Discard_Title)),
                T(nameof(Strings.ManualFiling_Cancel_Discard_Message)),
                T(nameof(Strings.ManualFiling_Cancel_Discard_Confirm)),
                T(nameof(Strings.ManualFiling_Cancel_Discard_Keep))));
            if (!confirmed) return;
        }
        _navigation.NavigateToFilings();
    }

    /// <summary>The form's inputs parsed into the values both Calculate and Save send to Application.</summary>
    private sealed record FilingInput(Guid ProfileId, DateOnly IncomeDate, decimal GrossAmount, decimal? NetReceived);

    private FilingInput ReadInput()
    {
        var incomeDate = IncomeDate.HasValue
            ? DateOnly.FromDateTime(IncomeDate.Value.Date)
            : default;

        var gross = AmountInput.Parse(GrossAmountText, PageCulture);
        var net = AmountInput.Parse(NetReceivedText, PageCulture);
        if (gross.IsInvalid || net.IsInvalid)
            throw new InvalidOperationException(GrossAmountError ?? NetReceivedError);

        decimal? netReceived = net.IsValid ? net.Value : null;
        return new FilingInput(_taxpayerProfileId ?? Guid.Empty, incomeDate, gross.Value, netReceived);
    }

    private Task CalculateAsync(CancellationToken ct) =>
        RunBusyAsync(
            () =>
            {
                var input = ReadInput();
                var command = new CalculateManualFilingCommand(
                    input.ProfileId,
                    SelectedIncomeType,
                    Ticker.Trim(),
                    input.IncomeDate,
                    SelectedCurrency,
                    input.GrossAmount,
                    input.NetReceived);
                return BackgroundWork.RunAsync(() => _calculateHandler.HandleAsync(command, ct), ct);
            },
            preview => Preview = preview);

    private Task SaveAsync(CancellationToken ct) =>
        RunBusyAsync(
            () =>
            {
                var input = ReadInput();
                var command = new CreateManualFilingCommand(
                    input.ProfileId,
                    SelectedIncomeType,
                    Ticker.Trim(),
                    input.IncomeDate,
                    SelectedCurrency,
                    input.GrossAmount,
                    input.NetReceived,
                    PaymentNotes: string.IsNullOrWhiteSpace(PaymentNotesText) ? null : PaymentNotesText.Trim());
                return BackgroundWork.RunAsync(() => _createHandler.HandleAsync(command, ct), ct);
            },
            _ => _navigation.NavigateToFilings());
}
