namespace Rentier.Application.Parsing;

/// <summary>
/// A parsed statement: its income events (withholding already paired onto each one), the
/// broker's embedded FX rates (cross-rate fallback only) and row-level diagnostics.
/// </summary>
/// <param name="AccountIds">
/// Account ids named in the statement's Account Information section (canonical, distinct,
/// first-seen order); empty when none could be read. Never log them.
/// </param>
/// <param name="UnreadableAccountRows">
/// 1-based account rows of that section that are blank, truncated or name an account which could not
/// be read, also when the same row names a readable one. The unreadable text itself is never kept.
/// </param>
public sealed record StatementParseResult(
    IReadOnlyList<DividendRecord> Dividends,
    IReadOnlyList<InterestRecord> Interest,
    IReadOnlyList<IbkrExchangeRate> EmbeddedRates,
    IReadOnlyList<ParseError> Errors,
    IReadOnlyList<string>? AccountIds = null,
    IReadOnlyList<int>? UnreadableAccountRows = null)
{
    public IReadOnlyList<string> AccountIds { get; init; } = AccountIds ?? [];

    public IReadOnlyList<int> UnreadableAccountRows { get; init; } = UnreadableAccountRows ?? [];
}
