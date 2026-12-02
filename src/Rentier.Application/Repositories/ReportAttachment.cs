namespace Rentier.Application.Repositories;

/// <summary>
/// A report's stored statement: the importer it came from, its dates, and the original
/// attachment bytes (null when none was stored).
/// </summary>
public sealed record ReportAttachment(Guid ImporterId, DateOnly ImportDate, DateOnly? EmailDate, byte[]? Content)
{
    /// <summary>The statement's date: the email date for synced reports, otherwise the import date.</summary>
    public DateOnly ReportDate => EmailDate ?? ImportDate;
}
