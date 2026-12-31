using System.Text;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Serialization;

namespace Rentier.Infrastructure.Tests.Serialization;

/// <summary>
/// Snapshot tests for PpOpoXmlSerializer using Verify.Xunit.
/// These tests verify the complete XML output structure remains stable.
/// </summary>
public class PpOpoXmlSerializerSnapshotTests
{
    private readonly PpOpoXmlSerializer _sut = new();

    // IMPORTANT: All test data must be deterministic (no random GUIDs, fixed dates)
    private static Filing MakeRepresentativeFiling() =>
        Filing.CreateFromIncome(
            new FilingInfo(
                incomeType: IncomeType.Dividend,
                payingEntity: "ACME Corp",
                incomeDate: new DateOnly(2025, 3, 15),
                grossIncomeRsd: 12345.50m,
                whtPaidRsd: 123.45m,
                grossTaxPayableRsd: 1234.55m,
                taxPayableRsd: 1111.10m),
            taxpayerProfileId: new Guid("00000000-0000-0000-0000-000000000001"),
            filingDeadline: new DateOnly(2025, 4, 30),
            provenance: new FilingProvenance());

    private static TaxpayerProfile MakeProfile() =>
        new(
            id: new Guid("00000000-0000-0000-0000-000000000002"),
            jmbg: "1234567890123",
            fullName: "Jovan Jovanovic",
            address: "Knez Mihailova 1",
            opstinaCode: "018",
            phoneNumber: "0612345678",
            email: "jovan@example.com");

    [Fact]
    public async Task Serialize_RepresentativeDividendFiling_MatchesSnapshot()
    {
        var bytes = _sut.Serialize(
            MakeRepresentativeFiling(),
            MakeProfile(),
            "IBAN: RS35170006000123456789 Model: 97 Poziv: 2025-0001").Value;

        var xml = Encoding.UTF8.GetString(bytes);

        await Verify(xml, "xml");
    }

    [Fact]
    public async Task Serialize_InterestIncomeFiling_MatchesSnapshot()
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(
                incomeType: IncomeType.Interest,
                payingEntity: "First Bank",
                incomeDate: new DateOnly(2025, 5, 10),
                grossIncomeRsd: 5000.00m,
                whtPaidRsd: 0m,
                grossTaxPayableRsd: 750.00m,
                taxPayableRsd: 750.00m),
            taxpayerProfileId: new Guid("00000000-0000-0000-0000-000000000003"),
            filingDeadline: new DateOnly(2025, 6, 15),
            provenance: new FilingProvenance());

        var bytes = _sut.Serialize(filing, MakeProfile(), "Interest payment reference").Value;
        var xml = Encoding.UTF8.GetString(bytes);

        await Verify(xml, "xml");
    }

    [Fact]
    public async Task Serialize_FilingWithPaymentReference_MatchesSnapshot()
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(
                incomeType: IncomeType.Dividend,
                payingEntity: "ACME Corp",
                incomeDate: new DateOnly(2025, 3, 15),
                grossIncomeRsd: 12345.50m,
                whtPaidRsd: 123.45m,
                grossTaxPayableRsd: 1234.55m,
                taxPayableRsd: 1111.10m),
            taxpayerProfileId: new Guid("00000000-0000-0000-0000-000000000001"),
            filingDeadline: new DateOnly(2025, 4, 30),
            provenance: new FilingProvenance());

        filing.AdvanceStatus(FilingStatus.Filed);
        filing.SetPaymentReference("REF-12345");

        var bytes = _sut.Serialize(filing, MakeProfile(), "REF-12345").Value;
        var xml = Encoding.UTF8.GetString(bytes);

        await Verify(xml, "xml");
    }

    /// <summary>
    /// Serbian Cyrillic and Latin text, XML special characters and a CDATA terminator in the
    /// free-text fields; the amounts are those of the representative filing.
    /// </summary>
    [Fact]
    public async Task Serialize_SerbianTextAndXmlSpecialCharacters_MatchesSnapshot()
    {
        var profile = new TaxpayerProfile(
            id: new Guid("00000000-0000-0000-0000-000000000002"),
            jmbg: "1234567890123",
            fullName: "Ђорђе Шћепановић",
            address: "Kneza Miloša 7 x]]>y",
            opstinaCode: "018",
            phoneNumber: "+381 64 123 4567",
            email: "dj@example.rs");

        var bytes = _sut.Serialize(
            MakeRepresentativeFiling(),
            profile,
            "Isplata <IBKR> & \"dividenda\" x]]>y").Value;

        var xml = Encoding.UTF8.GetString(bytes);

        await Verify(xml, "xml");
    }

    /// <summary>
    /// Regression baseline for a fully-populated filing (all optional fields set,
    /// Interest income type, non-trivial amounts).
    /// </summary>
    [Fact]
    public async Task Serialize_FullyPopulatedFilingDetails_MatchesSnapshot()
    {
        var filing = Filing.CreateFromIncome(
            new FilingInfo(
                incomeType: IncomeType.Interest,
                payingEntity: "Premium Bank d.o.o.",
                incomeDate: new DateOnly(2025, 2, 28),
                grossIncomeRsd: 98765.43m,
                whtPaidRsd: 987.65m,
                grossTaxPayableRsd: 14814.81m,
                taxPayableRsd: 13827.16m),
            taxpayerProfileId: new Guid("00000000-0000-0000-0000-000000000001"),
            filingDeadline: new DateOnly(2025, 4, 15),
            provenance: new FilingProvenance());

        filing.AdvanceStatus(FilingStatus.Filed);
        filing.SetPaymentReference("IBAN: RS35170006000987654321 Model: 97 Poziv: 2025-0042");

        var bytes = _sut.Serialize(filing, MakeProfile(), "IBAN: RS35170006000987654321 Model: 97 Poziv: 2025-0042").Value;
        var xml = Encoding.UTF8.GetString(bytes);

        await Verify(xml, "xml");
    }
}
