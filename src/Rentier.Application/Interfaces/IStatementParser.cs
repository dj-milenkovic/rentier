using Rentier.Application.Common;
using Rentier.Application.Parsing;

namespace Rentier.Application.Interfaces;

public interface IStatementParser
{
    /// <summary>Reads a broker statement into its income events and row-level diagnostics.</summary>
    /// <returns>
    /// The parsed statement. On failure, <c>Error.Message</c> is a fixed text that never contains
    /// statement content or exception text; it may be shown to the user and stored on the report.
    /// </returns>
    Task<Result<StatementParseResult, Error>> ParseAsync(
        Stream csvStream,
        CancellationToken cancellationToken = default);
}
