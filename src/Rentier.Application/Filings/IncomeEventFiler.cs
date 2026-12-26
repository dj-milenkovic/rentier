using System.Globalization;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;
using Rentier.Domain.Exceptions;
using Rentier.Domain.Services;
using Rentier.Domain.ValueObjects;

namespace Rentier.Application.Filings;

/// <summary>
/// Turns an income event into a PP-OPO filing — the one place that resolves the exchange rate,
/// computes the tax and deadline, and applies the duplicate/correction rule, for statement
/// imports and manual entries alike.
/// </summary>
public sealed class IncomeEventFiler
{
    private readonly IExchangeRateResolver _exchangeRateResolver;

    public IncomeEventFiler(IExchangeRateResolver exchangeRateResolver)
    {
        _exchangeRateResolver = exchangeRateResolver;
    }

    /// <summary>
    /// Computes what a filing for <paramref name="incomeEvent"/> would contain, without looking at
    /// or changing existing filings (used for previews).
    /// </summary>
    public async Task<Result<IncomeEventAssessment, Error>> AssessAsync(
        IncomeEvent incomeEvent, FilingContext context, CancellationToken ct = default)
    {
        var rate = await _exchangeRateResolver.ResolveAsync(
            incomeEvent.Date, incomeEvent.Currency, context.Holidays,
            brokerRates: context.BrokerRates, ct: ct);
        if (!rate.IsSuccess)
            return Result<IncomeEventAssessment, Error>.Failure(rate.Error);

        try
        {
            var info = TaxCalculationService.Calculate(
                new IncomeTaxInput(incomeEvent.IncomeType, incomeEvent.PayingEntity, incomeEvent.Date,
                    incomeEvent.Amount, incomeEvent.Currency, incomeEvent.Withholding, incomeEvent.Currency),
                rate.Value.Rate);
            var deadline = FilingDeadlineCalculator.CalculateDeadline(incomeEvent.Date, context.Holidays);

            return Result<IncomeEventAssessment, Error>.Success(new IncomeEventAssessment(info, rate.Value, deadline));
        }
        catch (DomainException ex)
        {
            return Result<IncomeEventAssessment, Error>.Failure(new Error(ErrorCodes.DOMAIN_ERROR, ex.Message));
        }
    }

    /// <summary>
    /// Assesses <paramref name="incomeEvent"/> and adds its filing to <paramref name="filings"/>
    /// unless a filing for the same income event (<see cref="IncomeEventKey"/>: taxpayer, income
    /// type, paying entity, income date and currency) already exists. A filing counts as the same
    /// only when both its gross RSD and its withholding RSD match; any other existing filing is a
    /// correction and nothing is added or changed. Inside a unit of work,
    /// filings staged earlier in the same operation count.
    /// Storage failures are not caught: they are not a property of the event.
    /// </summary>
    public async Task<FilingOutcome> FileAsync(
        IncomeEvent incomeEvent,
        FilingContext context,
        IFilingRepository filings,
        CancellationToken ct = default)
    {
        var assessment = await AssessAsync(incomeEvent, context, ct);
        if (!assessment.IsSuccess)
            return new FilingOutcome.Failed(assessment.Error);

        var (info, rate, deadline) = assessment.Value;

        var existing = await filings.GetByIncomeEventAsync(
            IncomeEventKey.For(context.TaxpayerProfileId, incomeEvent), ct);

        if (existing.Count > 0)
        {
            var sameAmounts = existing.FirstOrDefault(f => RecordsSameAmounts(f, info));
            if (sameAmounts is not null)
                return new FilingOutcome.AlreadyFiled(sameAmounts);

            var quoted = existing.FirstOrDefault(f => f.GrossIncomeRsd == info.GrossIncomeRsd) ?? existing[0];
            return new FilingOutcome.CorrectionDetected(quoted, info.GrossIncomeRsd, info.WhtPaidRsd,
                new Error(ErrorCodes.FILING_CORRECTION_DETECTED,
                    string.Create(CultureInfo.InvariantCulture,
                        $"A {incomeEvent.Currency} filing for '{incomeEvent.PayingEntity}' on {incomeEvent.Date:yyyy-MM-dd} already exists " +
                        $"with gross {quoted.GrossIncomeRsd:0.00} RSD and withholding {quoted.WhtPaidRsd:0.00} RSD; " +
                        $"this event yields gross {info.GrossIncomeRsd:0.00} RSD and withholding {info.WhtPaidRsd:0.00} RSD " +
                        $"(e.g. a broker correction). Review and adjust the filing manually.")));
        }

        try
        {
            var filing = Filing.CreateFromIncome(
                info, context.TaxpayerProfileId, deadline,
                new FilingProvenance(
                    ReportId: context.ReportId,
                    ExchangeRateSourceDate: rate.SourceDate,
                    ExchangeRateSourceType: rate.SourceType,
                    Ticker: incomeEvent.PayingEntity,
                    PaymentNotes: context.PaymentNotes,
                    IncomeCurrency: incomeEvent.Currency));

            await filings.AddAsync(filing, ct);
            return new FilingOutcome.Created(filing);
        }
        catch (DomainException ex)
        {
            return new FilingOutcome.Failed(new Error(ErrorCodes.DOMAIN_ERROR, ex.Message));
        }
    }

    private static bool RecordsSameAmounts(Filing filing, FilingInfo info) =>
        filing.GrossIncomeRsd == info.GrossIncomeRsd && filing.WhtPaidRsd == info.WhtPaidRsd;
}
