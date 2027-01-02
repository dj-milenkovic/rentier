using System.Globalization;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Filings;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;

namespace Rentier.Application.Handlers;

/// <summary>
/// Validates a manual entry and files it through <see cref="IncomeEventFiler"/> — the same rate,
/// tax, deadline and duplicate rules as statement imports — and returns the new filing's ID.
/// </summary>
public sealed class CreateManualFilingCommandHandler
    : ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>
{
    private readonly IncomeEventFiler _filer;
    private readonly IHolidayCalendarProvider _holidayCalendar;
    private readonly TimeProvider _timeProvider;
    private readonly IFilingRepository _filingRepository;

    public CreateManualFilingCommandHandler(
        IExchangeRateResolver exchangeRateResolver,
        IHolidayCalendarProvider holidayCalendar,
        IFilingRepository filingRepository,
        TimeProvider timeProvider)
    {
        _filer = new IncomeEventFiler(exchangeRateResolver);
        _holidayCalendar = holidayCalendar;
        _timeProvider = timeProvider;
        _filingRepository = filingRepository;
    }

    public async Task<Result<Guid, Error>> HandleAsync(
        CreateManualFilingCommand command, CancellationToken ct = default)
    {
        if (SavedText.Validate(
                Filing.NormalizePaymentNotes(command.PaymentNotes),
                ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES,
                "payment notes") is { } invalidText)
            return Result<Guid, Error>.Failure(invalidText);

        var incomeEvent = IncomeEvent.FromManualEntry(
            command.IncomeType, command.Ticker, command.IncomeDate,
            command.Currency, command.GrossAmount, command.NetReceived, _timeProvider.GetLocalToday());
        if (!incomeEvent.IsSuccess)
            return Result<Guid, Error>.Failure(incomeEvent.Error);

        var holidays = await _holidayCalendar.GetCalendarForAsync([incomeEvent.Value.Date], ct);
        if (!holidays.IsSuccess)
            return Result<Guid, Error>.Failure(holidays.Error);

        var context = new FilingContext(command.TaxpayerProfileId, holidays.Value, PaymentNotes: command.PaymentNotes);

        var outcome = await _filer.FileAsync(incomeEvent.Value, context, _filingRepository, ct);

        return outcome switch
        {
            FilingOutcome.Created created => Result<Guid, Error>.Success(created.Filing.Id),

            FilingOutcome.AlreadyFiled => Result<Guid, Error>.Failure(
                new Error(ErrorCodes.FILING_CREATE_DUPLICATE, "A filing with the same details already exists")),

            FilingOutcome.CorrectionDetected correction => Result<Guid, Error>.Failure(
                new Error(ErrorCodes.FILING_CORRECTION_DETECTED,
                    string.Create(CultureInfo.InvariantCulture,
                        $"A filing for '{incomeEvent.Value.PayingEntity}' on {incomeEvent.Value.Date:yyyy-MM-dd} already " +
                        $"exists with gross {correction.Existing.GrossIncomeRsd:0.00} RSD and withholding " +
                        $"{correction.Existing.WhtPaidRsd:0.00} RSD (this entry: gross {correction.NewGrossIncomeRsd:0.00} RSD, " +
                        $"withholding {correction.NewWhtPaidRsd:0.00} RSD). Edit or delete that filing instead of adding a second one."))),

            FilingOutcome.Failed failed => Result<Guid, Error>.Failure(failed.Error),

            _ => throw new System.Diagnostics.UnreachableException(
                $"Unhandled filing outcome {outcome.GetType().Name}."),
        };
    }
}
