using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Rentier.Application.DTOs;

namespace Rentier.Application.Common;

/// <summary>
/// A fingerprint of the stored holiday rows (date, name, source). The Holidays page saves the
/// fingerprint of the rows it loaded; the save is refused when the stored rows no longer match,
/// so a page opened before a background web import cannot delete the rows that import added.
/// </summary>
public static class HolidayRevision
{
    /// <summary>The fingerprint of <paramref name="holidays"/>; independent of their order.</summary>
    public static string Of(IEnumerable<HolidayEntryDto> holidays)
    {
        var text = new StringBuilder();
        foreach (var h in holidays
                     .OrderBy(h => h.Date)
                     .ThenBy(h => h.Name, StringComparer.Ordinal)
                     .ThenBy(h => h.Source))
        {
            text.Append(h.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                .Append('\t').Append(h.Name)
                .Append('\t').Append((int)h.Source)
                .Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
