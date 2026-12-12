using System.Globalization;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Repositories;
using Rentier.Domain.Entities;

namespace Rentier.Application.Handlers;

public sealed class ExportFilingCommandHandler
    : ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>
{
    private readonly IFilingRepository _filings;
    private readonly ITaxpayerProfileRepository _profiles;
    private readonly IXmlFilingSerializer _serializer;

    public ExportFilingCommandHandler(
        IFilingRepository filings,
        ITaxpayerProfileRepository profiles,
        IXmlFilingSerializer serializer)
    {
        _filings = filings;
        _profiles = profiles;
        _serializer = serializer;
    }

    public async Task<Result<ExportFilingResult, Error>> HandleAsync(
        ExportFilingCommand command, CancellationToken ct = default)
    {
        var filing = await _filings.GetByIdAsync(command.FilingId, ct);
        if (filing is null)
            return Result<ExportFilingResult, Error>.Failure(
                Error.NotFound($"Filing {command.FilingId} not found."));

        var profile = await _profiles.GetAsync(ct);
        if (profile is null)
            return Result<ExportFilingResult, Error>.Failure(
                Error.Domain("Taxpayer profile is required before exporting."));

        var paymentNotes = ResolvePaymentNotes(filing);

        var serializeResult = _serializer.Serialize(filing, profile, paymentNotes);
        if (!serializeResult.IsSuccess)
            return Result<ExportFilingResult, Error>.Failure(serializeResult.Error);

        var suggestedFileName = BuildFileName(filing);

        return Result<ExportFilingResult, Error>.Success(
            new ExportFilingResult(serializeResult.Value, suggestedFileName));
    }

    /// <summary>
    /// Resolves the text for PP-OPO field 3.3 ("Ostalo") from the filing's own snapshot, taken when
    /// the filing was created, so re-exporting a filed declaration never changes with the importer's
    /// current notes (or with the importer or report being deleted). NacinIsplate is always 3
    /// ("other"), so 3.3 must never be empty — blank notes fall back to
    /// <see cref="PpOpoDefaults.DEFAULT_PAYMENT_NOTES"/>.
    /// </summary>
    private static string ResolvePaymentNotes(Filing filing) =>
        string.IsNullOrWhiteSpace(filing.PaymentNotes) ? PpOpoDefaults.DEFAULT_PAYMENT_NOTES : filing.PaymentNotes;

    /// <summary>
    /// Builds the suggested export filename.
    /// Priority: Ticker → PayingEntity → "filing"
    /// Pattern: {yyyy}-{MM}-{identifier}.xml
    /// </summary>
    private static string BuildFileName(Filing filing)
    {
        var raw = FirstNonBlank(filing.Ticker, filing.PayingEntity);
        var identifier = Sanitize(raw);
        // Invariant: under a non-Gregorian OS calendar the year and month would not match the XML inside (#225).
        return string.Create(CultureInfo.InvariantCulture, $"{filing.IncomeDate:yyyy-MM}-{identifier}.xml");
    }

    /// <summary>Returns the first value that is not null/whitespace, or null if none qualify.</summary>
    private static string? FirstNonBlank(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static readonly char[] UnsafeChars = ['\\', '/', ':', '*', '?', '"', '<', '>', '|', ' '];

    private static string Sanitize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "filing";

        var result = raw.Trim();
        foreach (var ch in UnsafeChars)
            result = result.Replace(ch, '_');

        return string.IsNullOrEmpty(result) ? "filing" : result;
    }
}
