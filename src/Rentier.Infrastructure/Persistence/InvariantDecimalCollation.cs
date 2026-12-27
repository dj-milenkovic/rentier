using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Rentier.Infrastructure.Persistence;

/// <summary>
/// Replaces EF Core's culture-sensitive <c>EF_DECIMAL</c> collation. Compares stored decimal text
/// by numeric value using the invariant culture and never throws, because an exception inside a
/// SQLite callback cannot be handled. Text that does not parse sorts after every parsable value.
/// </summary>
internal static class InvariantDecimalCollation
{
    internal const string NAME = "EF_DECIMAL";

    private const NumberStyles STYLES = NumberStyles.Number | NumberStyles.AllowExponent;

    internal static int Compare(string x, string y)
    {
        var xParsed = decimal.TryParse(x, STYLES, CultureInfo.InvariantCulture, out var xValue);
        var yParsed = decimal.TryParse(y, STYLES, CultureInfo.InvariantCulture, out var yValue);

        if (xParsed && yParsed)
        {
            return decimal.Compare(xValue, yValue);
        }

        if (xParsed)
        {
            return -1;
        }

        if (yParsed)
        {
            return 1;
        }

        return string.CompareOrdinal(x, y);
    }

    /// <summary>Does nothing when <paramref name="connection"/> is not a <see cref="SqliteConnection"/>.</summary>
    internal static void Register(DbConnection connection)
    {
        if (connection is SqliteConnection sqlite)
        {
            sqlite.CreateCollation(NAME, Compare);
        }
    }
}
