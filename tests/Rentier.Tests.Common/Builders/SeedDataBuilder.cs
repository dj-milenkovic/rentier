using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Tests.Common.Fakes;

namespace Rentier.Tests.Common.Builders;

/// <summary>
/// Builds realistic, deterministic entity graphs for migration and integration tests.
/// All monetary values use decimal. All dates use DateOnly.
/// Entities are built using only public domain APIs (constructors + factory methods).
/// </summary>
public static class SeedDataBuilder
{
    public static readonly Guid PrimaryProfileId = new("a1b2c3d4-e5f6-7890-abcd-ef1234567890");
    public static readonly Guid SecondaryProfileId = new("b2c3d4e5-f6a7-8901-bcde-f12345678901");
    public static readonly Guid MailboxId = new("c3d4e5f6-a7b8-9012-cdef-123456789012");

    public static TaxpayerProfile PrimaryProfile() =>
        new(PrimaryProfileId, "1234567890123", "Petar Petrović",
            "Bulevar Kralja Aleksandra 123", "018",
            phoneNumber: "+381111234567", email: "petar@example.com");

    public static TaxpayerProfile SecondaryProfile() =>
        new(SecondaryProfileId, "9876543210987", "Marija Marković",
            "Knez Mihailova 45", "013");

    public static IReadOnlyList<PublicHoliday> SerbianHolidays2024() =>
    [
        PublicHoliday.Create(new DateOnly(2024,  1,  1), "Nova Godina"),
        PublicHoliday.Create(new DateOnly(2024,  1,  2), "Nova Godina (drugi dan)"),
        PublicHoliday.Create(new DateOnly(2024,  1,  7), "Božić"),
        PublicHoliday.Create(new DateOnly(2024,  2, 15), "Dan državnosti"),
        PublicHoliday.Create(new DateOnly(2024,  2, 16), "Dan državnosti (drugi dan)"),
        PublicHoliday.Create(new DateOnly(2024,  5,  1), "Praznik rada"),
        PublicHoliday.Create(new DateOnly(2024,  5,  2), "Praznik rada (drugi dan)"),
        PublicHoliday.Create(new DateOnly(2024, 11, 11), "Dan primirja"),
    ];

    public static HolidayYearRange HolidayYearRange2024To2026() => new(2024, 2026);

    public static Mailbox Mailbox() =>
        new(MailboxId, "imap.example.com", 993, "user@example.com",
            new MailboxCursor.SyncedTo(new DateOnly(2024, 1, 1), 42L));

    public static Importer LinkedImporter(Guid taxpayerProfileId, Guid mailboxId)
    {
        var imp = Importer.Create("IBKR Primary Account");
        imp.UpdateDetails(new ImporterDetails("IBKR Primary Account", ReportType.IbkrCsv,
            taxpayerProfileId, mailboxId,
            "no-reply@ibkr.com", "Activity Statement",
            @"U\d{8}\.csv", "Standard payment notes"));
        return imp;
    }

    public static Importer StandaloneImporter()
    {
        var imp = Importer.Create("Manual Import");
        imp.UpdateDetails(new ImporterDetails("Manual Import", ReportType.IbkrCsv,
            TaxpayerProfileId: null, MailboxId: null,
            FromFilter: "", SubjectFilter: "", AttachmentRegex: "", PaymentNotes: ""));
        return imp;
    }

    /// <summary>
    /// Returns EUR/USD/CHF rates for 10 consecutive days with 6-decimal-place values
    /// chosen to expose floating-point precision issues.
    /// </summary>
    public static IReadOnlyList<ExchangeRate> ExchangeRates()
    {
        var rates = new List<ExchangeRate>();
        var currencies = new[] { ("EUR", 117.123456m), ("USD", 108.654321m), ("CHF", 122.987654m) };
        var startDate = new DateOnly(2024, 3, 1);
        for (var i = 0; i < 10; i++)
        {
            foreach (var (ccy, baseRate) in currencies)
                rates.Add(new ExchangeRate(startDate.AddDays(i), ccy, baseRate + i * 0.001234m));
        }
        return rates;
    }

    /// <summary>
    /// The exact GrossIncomeRsd values seeded by <see cref="Filings"/>, sorted ascending.
    /// Used by upgrade tests to verify no data loss or precision corruption.
    /// </summary>
    public static IReadOnlyList<decimal> KnownGrossAmountsSorted() =>
    [
        9876.54m, 33000.00m, 44321.67m, 56789.01m, 87654.32m, 123456.78m,
    ];
}
