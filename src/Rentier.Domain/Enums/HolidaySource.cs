namespace Rentier.Domain.Enums;

/// <summary>Where a stored public holiday came from.</summary>
public enum HolidaySource
{
    /// <summary>
    /// Added or edited by the user on the Holidays settings page. Rows stored before the source
    /// was tracked (migration 0019) are also <see cref="Manual"/>. A web import never changes these.
    /// </summary>
    Manual = 0,

    /// <summary>Imported from the web holiday calendar and not edited since.</summary>
    Web = 1,
}
