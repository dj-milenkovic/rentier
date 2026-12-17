using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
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
using Rentier.Desktop.Services;
using Rentier.Domain.Enums;

namespace Rentier.Desktop.ViewModels;

public sealed class ManualFilingViewModel : BusyViewModelBase, IActivatableViewModel
{
    public ViewModelActivator Activator { get; } = new();

    // ── Static lists ─────────────────────────────────────────────────────────

    public static IReadOnlyList<string> AvailableCurrencies => NbsCurrencies.All;

    // ── Backing fields ───────────────────────────────────────────────────────

    private IncomeType _selectedIncomeType = IncomeType.Dividend;
    private string _ticker = "";
    private DateTimeOffset? _incomeDate = null;
    private string _selectedCurrency = "USD";
    private string _grossAmountText = "";
    private string _netReceivedText = "";
    private string _paymentNotesText = PpOpoDefaults.DEFAULT_PAYMENT_NOTES;
    private ManualFilingPreviewDto? _preview = null;
    private bool _hasNoProfile = false;
    private bool _isDirty = false;
    private Guid? _taxpayerProfileId = null;

    private readonly ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>> _calculateHandler;
    private readonly ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>> _createHandler;
    private readonly IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> _profileQueryHandler;
    private readonly IConfirmationService _confirmation;
    private readonly INavigationService _navigation;

    // ── Properties ───────────────────────────────────────────────────────────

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
    /// The number format amounts are typed in: the one given to the constructor, else the current
    /// culture when the page opens (the OS regional format, or the app's Number format setting).
    /// Captured once so the parser, the placeholder and the error example always agree.
    /// </summary>
    private CultureInfo AmountCulture => _amountCulture;

    /// <summary>Shown under the gross field when its text is not an amount in <see cref="AmountCulture"/>; null otherwise.</summary>
    public string? GrossAmountError => FormatError(AmountInput.Parse(GrossAmountText, AmountCulture));

    /// <summary>Shown under the net field when its text is not an amount in <see cref="AmountCulture"/>; null otherwise.</summary>
    public string? NetReceivedError => FormatError(AmountInput.Parse(NetReceivedText, AmountCulture));

    /// <summary>Placeholder for both amount fields, showing an example in the user's number format.</summary>
    public string AmountPlaceholder =>
        string.Format(CultureInfo.InvariantCulture, T(nameof(Strings.ManualFiling_Amount_Placeholder)), AmountInput.Example(AmountCulture));

    private string? FormatError(AmountParse parse) => parse switch
    {
        { IsAmbiguous: true } => string.Format(CultureInfo.InvariantCulture, T(nameof(Strings.ManualFiling_Error_AmountAmbiguous)),
            AmountInput.WholeNumberText(parse.Value, AmountCulture), AmountInput.DecimalReadingText(parse.Value, AmountCulture)),
        { IsInvalid: true } => string.Format(CultureInfo.InvariantCulture, T(nameof(Strings.ManualFiling_Error_AmountFormat)), AmountInput.Example(AmountCulture)),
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
        private set
        {
            this.RaiseAndSetIfChanged(ref _hasNoProfile, value);
            this.RaisePropertyChanged(nameof(HasActualError));
        }
    }

    /// <summary>True only when there is an error that is not the no-profile info state.</summary>
    public bool HasActualError => ErrorMessage != null && !HasNoProfile;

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

            var dateText = Preview.ExchangeRateSourceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return Preview.ExchangeRateSourceType switch
            {
                ExchangeRateSourceType.Exact => string.Format(T(nameof(Strings.ManualFiling_RateSource_Exact)), dateText),
                _ => string.Format(T(nameof(Strings.ManualFiling_RateSource_Fallback)), dateText),
            };
        }
    }

    // Helper properties for RadioButton binding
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

    // ── Commands ─────────────────────────────────────────────────────────────

    public ReactiveCommand<RxVoid, RxVoid> CalculateCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }
    public ReactiveCommand<RxVoid, RxVoid> ClearErrorCommand { get; }

    // ── Constructor ──────────────────────────────────────────────────────────

    private readonly ILocalizationService _loc;
    private readonly CultureInfo _amountCulture;

    /// <summary>Resolves UI text in the user's language (neutral English without DI).</summary>
    private string T(string key) => _loc[key];

    public ManualFilingViewModel(
        ManualFilingHandlers handlers,
        IConfirmationService confirmation,
        INavigationService navigation,
        ISequencer? scheduler = null,
        ILocalizationService? localization = null,
        TimeProvider? timeProvider = null,
        CultureInfo? culture = null)
    {
        _loc = localization ?? LocalizationService.CreateEnglish();
        _amountCulture = culture ?? CultureInfo.CurrentCulture;
        var today = (timeProvider ?? TimeProvider.System).GetLocalToday();
        IncomeDateMaxYear = new DateTimeOffset(today.Year, 12, 31, 0, 0, 0, TimeSpan.Zero);
        _calculateHandler = handlers.Calculate;
        _createHandler = handlers.Create;
        _profileQueryHandler = handlers.GetProfile;
        _confirmation = confirmation;
        _navigation = navigation;
        scheduler ??= RxSchedulers.MainThreadScheduler;

        // CalculateCommand canExecute: ticker not blank, gross a positive amount, net empty or an
        // amount (never silently dropped, #262), date set, not loading
        var canCalculate = this.WhenAnyValue(
            x => x.Ticker,
            x => x.GrossAmountText,
            x => x.NetReceivedText,
            x => x.IncomeDate,
            x => x.IsLoading,
            (ticker, grossText, netText, date, loading) =>
                !string.IsNullOrWhiteSpace(ticker) &&
                AmountInput.Parse(grossText, AmountCulture) is { IsValid: true, Value: > 0 } &&
                !AmountInput.Parse(netText, AmountCulture).IsInvalid &&
                date != null &&
                !loading);

        // SaveCommand canExecute: preview is set, not loading
        var canSave = this.WhenAnyValue(
            x => x.Preview,
            x => x.IsLoading,
            (preview, loading) => preview != null && !loading);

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
            // C3: profile load moved out of constructor to avoid fire-and-forget task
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
            // Language switch: rebuild the localized amount texts (the localizer outlives this page).
            _loc.CultureChanged
                .Subscribe(_ =>
                {
                    this.RaisePropertyChanged(nameof(AmountPlaceholder));
                    this.RaisePropertyChanged(nameof(GrossAmountError));
                    this.RaisePropertyChanged(nameof(NetReceivedError));
                })
                .DisposeWith(disposables);
        });

        // Clear preview and mark form dirty when any input changes (skip initial emission)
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

    // ── Command implementations ───────────────────────────────────────────────

    private async Task LoadProfileAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _profileQueryHandler.HandleAsync(new GetTaxpayerProfileQuery(), ct);
            if (!result.IsSuccess)
                ErrorMessage = result.Error.Message;
            else if (result.Value is null)
            {
                // Show as an informational callout rather than a red error
                HasNoProfile = true;
                ErrorMessage = T(nameof(Strings.ManualFiling_Error_NoProfile)); // kept for test compatibility
            }
            else
                _taxpayerProfileId = result.Value.Id;
        }
        catch
        {
            // Non-critical — will surface as validation error when user tries to save
        }
    }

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

        var gross = AmountInput.Parse(GrossAmountText, AmountCulture);
        var net = AmountInput.Parse(NetReceivedText, AmountCulture);
        // canCalculate keeps unreadable amounts away from here; never guess one into a tax return.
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
                return _calculateHandler.HandleAsync(
                    new CalculateManualFilingCommand(
                        input.ProfileId,
                        SelectedIncomeType,
                        Ticker.Trim(),
                        input.IncomeDate,
                        SelectedCurrency,
                        input.GrossAmount,
                        input.NetReceived),
                    ct);
            },
            preview => Preview = preview);

    private Task SaveAsync(CancellationToken ct) =>
        RunBusyAsync(
            () =>
            {
                var input = ReadInput();
                return _createHandler.HandleAsync(
                    new CreateManualFilingCommand(
                        input.ProfileId,
                        SelectedIncomeType,
                        Ticker.Trim(),
                        input.IncomeDate,
                        SelectedCurrency,
                        input.GrossAmount,
                        input.NetReceived,
                        PaymentNotes: string.IsNullOrWhiteSpace(PaymentNotesText) ? null : PaymentNotesText.Trim()),
                    ct);
            },
            _ => _navigation.NavigateToFilings());
}
