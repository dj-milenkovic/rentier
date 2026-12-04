using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Filings;
using Rentier.Application.Interfaces;

namespace Rentier.Application.Handlers;

/// <summary>
/// Previews a manual entry: the tax, deadline and exchange rate <see cref="IncomeEventFiler"/>
/// would file. Nothing is persisted.
/// </summary>
public sealed class CalculateManualFilingCommandHandler
    : ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>
{
    private readonly IncomeEventFiler _filer;
    private readonly IHolidayCalendarProvider _holidayCalendar;
    private readonly TimeProvider _timeProvider;

    public CalculateManualFilingCommandHandler(
        IExchangeRateResolver exchangeRateResolver,
        IHolidayCalendarProvider holidayCalendar,
        TimeProvider timeProvider)
    {
        _filer = new IncomeEventFiler(exchangeRateResolver);
        _holidayCalendar = holidayCalendar;
        _timeProvider = timeProvider;
    }

    public async Task<Result<ManualFilingPreviewDto, Error>> HandleAsync(
        CalculateManualFilingCommand command, CancellationToken ct = default)
    {
        var incomeEvent = IncomeEvent.FromManualEntry(
            command.IncomeType, command.Ticker, command.IncomeDate,
            command.Currency, command.GrossAmount, command.NetReceived, _timeProvider.GetLocalToday());
        if (!incomeEvent.IsSuccess)
            return Result<ManualFilingPreviewDto, Error>.Failure(incomeEvent.Error);

        var holidays = await _holidayCalendar.GetCalendarForAsync([incomeEvent.Value.Date], ct);
        if (!holidays.IsSuccess)
            return Result<ManualFilingPreviewDto, Error>.Failure(holidays.Error);

        var assessment = await _filer.AssessAsync(
            incomeEvent.Value, new FilingContext(command.TaxpayerProfileId, holidays.Value), ct);
        if (!assessment.IsSuccess)
            return Result<ManualFilingPreviewDto, Error>.Failure(assessment.Error);

        var (tax, rate, deadline) = assessment.Value;
        return Result<ManualFilingPreviewDto, Error>.Success(new ManualFilingPreviewDto(
            tax.GrossIncomeRsd,
            tax.WhtPaidRsd,
            tax.GrossTaxPayableRsd,
            tax.TaxPayableRsd,
            deadline,
            rate.Rate.RateToRsd,
            rate.SourceDate,
            rate.SourceType));
    }
}
