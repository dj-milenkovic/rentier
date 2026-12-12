using System.Globalization;
using System.Text;
using System.Xml.Linq;
using FluentAssertions;
using Rentier.Domain.Entities;
using Rentier.Domain.Enums;
using Rentier.Domain.ValueObjects;
using Rentier.Infrastructure.Serialization;
using Rentier.Tests.Common.Globalization;
using Xunit;

namespace Rentier.Infrastructure.Tests.Serialization;

[Trait("Category", "Integration")]
public class PpOpoXmlSerializerTests
{
    private static readonly XNamespace Ns1 = "http://pid.purs.gov.rs";

    private readonly PpOpoXmlSerializer _sut = new();

    private static Filing MakeFiling(
        IncomeType incomeType = IncomeType.Dividend,
        DateOnly? incomeDate = null,
        DateOnly? deadline = null,
        decimal grossIncome = 12345.50m,
        decimal whtPaid = 123.45m,
        decimal grossTaxPayable = 1234.55m,
        decimal taxPayable = 1111.10m)
    {
        var date = incomeDate ?? new DateOnly(2025, 3, 15);
        var dl = deadline ?? new DateOnly(2025, 4, 30);
        return Filing.CreateFromIncome(
            new FilingInfo(incomeType, "ACME Corp", date, grossIncome, whtPaid, grossTaxPayable, taxPayable),
            Guid.NewGuid(), dl, new FilingProvenance());
    }

    private static TaxpayerProfile MakeProfile(
        string jmbg = "1234567890123",
        string fullName = "John Doe",
        string address = "Main St 1",
        string opstinaCode = "018",
        string? phone = null,
        string? email = null)
        => new TaxpayerProfile(Guid.NewGuid(), jmbg, fullName, address, opstinaCode, phone, email);

    private static XElement ParseRoot(byte[] bytes)
    {
        var xml = Encoding.UTF8.GetString(bytes);
        return XDocument.Parse(xml).Root!;
    }

    // ── T005: Root element, namespace, section structure ─────────────────────

    [Fact]
    public void Serialize_RootElement_IsNs1PodaciPoreskeDeklaracije()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);

        root.Name.LocalName.Should().Be("PodaciPoreskeDeklaracije");
        root.Name.Namespace.NamespaceName.Should().Be("http://pid.purs.gov.rs");
    }

    [Fact]
    public void Serialize_RootElement_HasXmlnsNs1Attribute()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var xml = Encoding.UTF8.GetString(bytes);

        xml.Should().Contain("xmlns:ns1=\"http://pid.purs.gov.rs\"");
    }

    [Fact]
    public void Serialize_AllTopLevelChildren_HaveNs1Prefix()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);

        foreach (var child in root.Elements())
        {
            child.Name.Namespace.Should().Be(Ns1,
                $"element <{child.Name.LocalName}> must use the ns1 namespace");
        }
    }

    [Fact]
    public void Serialize_PodaciOPrijavi_ContainsVrstaPrijaveObracunskiPeriodAndRok()
    {
        var bytes = _sut.Serialize(MakeFiling(incomeDate: new DateOnly(2025, 3, 15)), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        var section = root.Element(Ns1 + "PodaciOPrijavi")!;

        section.Should().NotBeNull();
        section.Element(Ns1 + "VrstaPrijave")!.Value.Should().Be("1");
        section.Element(Ns1 + "ObracunskiPeriod")!.Value.Should().Be("2025-03");
        section.Element(Ns1 + "DatumOstvarivanjaPrihoda")!.Value.Should().Be("2025-03-15");
        section.Element(Ns1 + "Rok")!.Value.Should().Be("1");
        section.Element(Ns1 + "DatumDospelostiObaveze")!.Value.Should().Be("2025-04-30");
    }

    [Fact]
    public void Serialize_PodaciOPoreskomObvezniku_ContainsFlatPibJmbgSiblingAndAllFields()
    {
        var profile = MakeProfile(
            jmbg: "1234567890123",
            fullName: "John Doe",
            address: "Main St 1",
            opstinaCode: "110",
            phone: "0611234567",
            email: "john@example.com");
        var bytes = _sut.Serialize(MakeFiling(), profile, string.Empty).Value;
        var root = ParseRoot(bytes);
        var section = root.Element(Ns1 + "PodaciOPoreskomObvezniku")!;

        section.Should().NotBeNull();
        // PoreskiIdentifikacioniBroj is now a flat text element (no child element)
        var pid = section.Element(Ns1 + "PoreskiIdentifikacioniBroj")!;
        pid.Should().NotBeNull();
        pid.HasElements.Should().BeFalse("PoreskiIdentifikacioniBroj must be a flat text element");
        pid.Value.Should().Be("1234567890123");
        // JMBGPodnosiocaPrijave is a direct sibling of ImePrezimeObveznika etc.
        section.Element(Ns1 + "JMBGPodnosiocaPrijave")!.Value.Should().Be("1234567890123");
        // CDATA-wrapped fields — XDocument.Parse strips CDATA markers; trim whitespace padding
        section.Element(Ns1 + "ImePrezimeObveznika")!.Value.Trim().Should().Be("John Doe");
        section.Element(Ns1 + "UlicaBrojPoreskogObveznika")!.Value.Trim().Should().Be("Main St 1");
        section.Element(Ns1 + "PrebivalisteOpstina")!.Value.Should().Be("110");
        section.Element(Ns1 + "TelefonKontaktOsobe")!.Value.Should().Be("0611234567");
        section.Element(Ns1 + "ElektronskaPosta")!.Value.Should().Be("john@example.com");
    }

    [Fact]
    public void Serialize_ImePrezimeObveznika_IsCdataWrappedInRawXml()
    {
        var profile = MakeProfile(fullName: "Jovan Jovanovic");
        var bytes = _sut.Serialize(MakeFiling(), profile, string.Empty).Value;
        var xml = Encoding.UTF8.GetString(bytes);

        xml.Should().Contain("<![CDATA[");
        xml.Should().Contain("Jovan Jovanovic");
    }

    [Fact]
    public void Serialize_UlicaBrojPoreskogObveznika_IsCdataWrappedInRawXml()
    {
        var profile = MakeProfile(address: "Main St 1");
        var bytes = _sut.Serialize(MakeFiling(), profile, string.Empty).Value;
        var xml = Encoding.UTF8.GetString(bytes);

        // Address must be inside CDATA — check the raw XML contains CDATA and the address value
        xml.Should().Contain("<![CDATA[");
        xml.Should().Contain("Main St 1");
    }

    [Fact]
    public void Serialize_DeklarisaniPodaciOVrstamaPrihoda_WrapperExists()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);

        root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda").Should().NotBeNull(
            "income rows must be wrapped in DeklarisaniPodaciOVrstamaPrihoda");
    }

    [Fact]
    public void Serialize_PodaciOVrstamaPrihoda_ContainsRedniBrojAndSifra()
    {
        var bytes = _sut.Serialize(MakeFiling(IncomeType.Dividend), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        // Income row is now nested inside DeklarisaniPodaciOVrstamaPrihoda
        var wrapper = root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda")!;
        var section = wrapper.Element(Ns1 + "PodaciOVrstamaPrihoda")!;

        section.Should().NotBeNull();
        section.Element(Ns1 + "RedniBroj")!.Value.Should().Be("1");
        section.Element(Ns1 + "SifraVrstePrihoda")!.Value.Should().Be("111402000");
    }

    [Fact]
    public void Serialize_PodaciOVrstamaPrihoda_DoesNotContainDatesOrContributionFields()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        var incomeRow = root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda")!
                           .Element(Ns1 + "PodaciOVrstamaPrihoda")!;

        // Dates moved to PodaciOPrijavi; contribution fields removed entirely; PorezZaUplatu IS present
        incomeRow.Element(Ns1 + "DatumOstvarivanjaPrihoda").Should().BeNull();
        incomeRow.Element(Ns1 + "DatumDospelostiObaveze").Should().BeNull();
        incomeRow.Element(Ns1 + "NormaraniTroskovi").Should().BeNull();
        incomeRow.Element(Ns1 + "OsnovicaZaDoprinose").Should().BeNull();
    }

    [Fact]
    public void Serialize_PodaciOVrstamaPrihoda_ContainsPorezZaUplatu()
    {
        var filing = MakeFiling(taxPayable: 1111.10m);
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        var incomeRow = root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda")!
                           .Element(Ns1 + "PodaciOVrstamaPrihoda")!;

        incomeRow.Element(Ns1 + "PorezZaUplatu")!.Value.Should().Be("1111.10");
    }

    [Fact]
    public void Serialize_UkupnoSection_Exists()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);

        root.Element(Ns1 + "Ukupno").Should().NotBeNull();
    }

    [Fact]
    public void Serialize_UkupnoSection_ContainsAllMonetaryFields()
    {
        var filing = MakeFiling(grossIncome: 12345.50m, whtPaid: 123.45m, grossTaxPayable: 1234.55m, taxPayable: 1111.10m);
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        var ukupno = root.Element(Ns1 + "Ukupno")!;

        ukupno.Element(Ns1 + "FondSati")!.Value.Should().Be("0.00");
        ukupno.Element(Ns1 + "BrutoPrihod")!.Value.Should().Be("12345.50");
        ukupno.Element(Ns1 + "OsnovicaZaPorez")!.Value.Should().Be("12345.50");
        ukupno.Element(Ns1 + "ObracunatiPorez")!.Value.Should().Be("1234.55");
        ukupno.Element(Ns1 + "PorezPlacenDrugojDrzavi")!.Value.Should().Be("123.45");
        ukupno.Element(Ns1 + "PorezZaUplatu")!.Value.Should().Be("1111.10");
        ukupno.Element(Ns1 + "OsnovicaZaDoprinose")!.Value.Should().Be("0.00");
        ukupno.Element(Ns1 + "PIO")!.Value.Should().Be("0.00");
        ukupno.Element(Ns1 + "ZDRAVSTVO")!.Value.Should().Be("0.00");
        ukupno.Element(Ns1 + "NEZAPOSLENOST")!.Value.Should().Be("0.00");
        // Old fields that no longer exist
        ukupno.Element(Ns1 + "NormaraniTroskovi").Should().BeNull();
        ukupno.Element(Ns1 + "ObracunatiDoprinosi").Should().BeNull();
    }

    [Fact]
    public void Serialize_KamataSection_ExistsWithZeroValues()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        var kamata = root.Element(Ns1 + "Kamata")!;

        kamata.Should().NotBeNull();
        kamata.Element(Ns1 + "PorezZaUplatu")!.Value.Should().Be("0.00");
        kamata.Element(Ns1 + "OsnovicaZaDoprinose")!.Value.Should().Be("0.00");
        kamata.Element(Ns1 + "PIO")!.Value.Should().Be("0.00");
        kamata.Element(Ns1 + "ZDRAVSTVO")!.Value.Should().Be("0.00");
        kamata.Element(Ns1 + "NEZAPOSLENOST")!.Value.Should().Be("0.00");
        // Old field that no longer exists
        kamata.Element(Ns1 + "DoprinosiZaUplatu").Should().BeNull();
    }

    [Fact]
    public void Serialize_PodaciODodatnojKamati_ExistsAsEmptyElement()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        var dodKamata = root.Element(Ns1 + "PodaciODodatnojKamati");

        dodKamata.Should().NotBeNull();
        dodKamata!.HasElements.Should().BeFalse();
        dodKamata.Value.Should().BeEmpty();
    }

    // ── T006: Encoding declaration ────────────────────────────────────────────

    [Fact]
    public void Serialize_EncodingDeclaration_IsUppercaseUtf8()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var xml = Encoding.UTF8.GetString(bytes);

        xml.Should().Contain("encoding=\"UTF-8\"");
    }

    [Fact]
    public void Serialize_Output_IsUtf8WithoutBom()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;

        bytes[0].Should().NotBe(0xEF);
        var xml = Encoding.UTF8.GetString(bytes);
        xml.Should().StartWith("<?xml");
    }

    // ── T008: OsnovicaZaPorez maps to GrossIncomeRsd (bug fix) ───────────────

    [Fact]
    public void OsnovicaZaPorezMapsToGrossIncomeNotGrossTax()
    {
        // whtPaid=0 so taxPayable == grossTaxPayable satisfies the domain invariant.
        // The test distinguishes OsnovicaZaPorez (grossIncome) from ObracunatiPorez (grossTaxPayable).
        var filing = MakeFiling(grossIncome: 100_000.00m, whtPaid: 0m, grossTaxPayable: 15_000.00m, taxPayable: 15_000.00m);
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);

        var incomeRow = root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda")!
                           .Element(Ns1 + "PodaciOVrstamaPrihoda")!;
        incomeRow.Element(Ns1 + "OsnovicaZaPorez")!.Value
            .Should().Be(100_000.00m.ToString("F2", CultureInfo.InvariantCulture));
        incomeRow.Element(Ns1 + "ObracunatiPorez")!.Value
            .Should().Be(15_000.00m.ToString("F2", CultureInfo.InvariantCulture));

        var ukupno = root.Element(Ns1 + "Ukupno")!;
        ukupno.Element(Ns1 + "OsnovicaZaPorez")!.Value
            .Should().Be(100_000.00m.ToString("F2", CultureInfo.InvariantCulture));
        ukupno.Element(Ns1 + "ObracunatiPorez")!.Value
            .Should().Be(15_000.00m.ToString("F2", CultureInfo.InvariantCulture));
    }

    // ── Legacy / retained tests ───────────────────────────────────────────────

    [Fact]
    public void Serialize_Dividend_SifraIs111402000()
    {
        var bytes = _sut.Serialize(MakeFiling(IncomeType.Dividend), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "SifraVrstePrihoda").Single().Value.Should().Be("111402000");
    }

    [Fact]
    public void Serialize_Interest_SifraIs111401000()
    {
        var bytes = _sut.Serialize(MakeFiling(IncomeType.Interest), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "SifraVrstePrihoda").Single().Value.Should().Be("111401000");
    }

    [Fact]
    public void Serialize_AllMonetaryFields_FormattedWithTwoDp()
    {
        var filing = MakeFiling(grossIncome: 12345.50m, whtPaid: 123.45m,
            grossTaxPayable: 1234.55m, taxPayable: 1111.10m);
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        var incomeRow = root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda")!
                           .Element(Ns1 + "PodaciOVrstamaPrihoda")!;

        incomeRow.Element(Ns1 + "BrutoPrihod")!.Value.Should().Be("12345.50");
        incomeRow.Element(Ns1 + "PorezPlacenDrugojDrzavi")!.Value.Should().Be("123.45");
        incomeRow.Element(Ns1 + "OsnovicaZaPorez")!.Value.Should().Be("12345.50");
        incomeRow.Element(Ns1 + "ObracunatiPorez")!.Value.Should().Be("1234.55");
        incomeRow.Element(Ns1 + "PorezZaUplatu")!.Value.Should().Be("1111.10");
    }

    [Fact]
    public void Serialize_ZeroAmount_FormattedAs0Dot00()
    {
        var filing = MakeFiling(grossIncome: 0m, whtPaid: 0m, grossTaxPayable: 0m, taxPayable: 0m);
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "BrutoPrihod").First().Value.Should().Be("0.00");
    }

    [Fact]
    public void Serialize_IncomeDate_IsInPodaciOPrijavi_FormattedAsYyyyMmDd()
    {
        var filing = MakeFiling(incomeDate: new DateOnly(2025, 3, 15));
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);

        // DatumOstvarivanjaPrihoda must be in PodaciOPrijavi, not in the income row
        var prijavi = root.Element(Ns1 + "PodaciOPrijavi")!;
        prijavi.Element(Ns1 + "DatumOstvarivanjaPrihoda")!.Value.Should().Be("2025-03-15");
        // Must NOT appear in the income row
        var incomeRow = root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda")!
                           .Element(Ns1 + "PodaciOVrstamaPrihoda")!;
        incomeRow.Element(Ns1 + "DatumOstvarivanjaPrihoda").Should().BeNull();
    }

    [Fact]
    public void Serialize_FilingDeadline_IsInPodaciOPrijavi_FormattedAsYyyyMmDd()
    {
        var filing = MakeFiling(deadline: new DateOnly(2025, 4, 30));
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);

        // DatumDospelostiObaveze must be in PodaciOPrijavi, not in the income row
        var prijavi = root.Element(Ns1 + "PodaciOPrijavi")!;
        prijavi.Element(Ns1 + "DatumDospelostiObaveze")!.Value.Should().Be("2025-04-30");
        // Must NOT appear in the income row
        var incomeRow = root.Element(Ns1 + "DeklarisaniPodaciOVrstamaPrihoda")!
                           .Element(Ns1 + "PodaciOVrstamaPrihoda")!;
        incomeRow.Element(Ns1 + "DatumDospelostiObaveze").Should().BeNull();
    }

    [Fact]
    public void Serialize_ObracunskiPeriod_IsYyyyMm()
    {
        var filing = MakeFiling(incomeDate: new DateOnly(2025, 3, 15));
        var bytes = _sut.Serialize(filing, MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "ObracunskiPeriod").Single().Value.Should().Be("2025-03");
    }

    [Fact]
    public void Serialize_NullPhoneNumber_EmptyElement()
    {
        var profile = MakeProfile(phone: null);
        var bytes = _sut.Serialize(MakeFiling(), profile, string.Empty).Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "TelefonKontaktOsobe").Single().Value.Should().BeEmpty();
    }

    [Fact]
    public void Serialize_PaymentNotes_AppearsInOstalo()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), "IBAN: RS12345 REF: 12345").Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "Ostalo").Single().Value.Should().Be("IBAN: RS12345 REF: 12345");
    }

    [Fact]
    public void Serialize_PaymentNotesWithSerbianDiacritics_PreservedInOstalo()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), "Isplata na brokerski račun").Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "Ostalo").Single().Value.Should().Be("Isplata na brokerski račun");
    }

    [Fact]
    public void Serialize_NacinIsplate_AlwaysThree()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "NacinIsplate").Single().Value.Should().Be("3");
    }

    [Fact]
    public void Serialize_Root_HasXmlnsXsiAttribute()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var xml = Encoding.UTF8.GetString(bytes);

        xml.Should().Contain("xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"");
    }

    [Fact]
    public void Serialize_VrstaPrijave_AlwaysOne()
    {
        var bytes = _sut.Serialize(MakeFiling(), MakeProfile(), string.Empty).Value;
        var root = ParseRoot(bytes);
        root.Descendants(Ns1 + "VrstaPrijave").Single().Value.Should().Be("1");
    }

    // ── Year boundary (#189) ─────────────────────────────────────────────────

    [Fact]
    public void Serialize_IncomeDec31_ObracunskiPeriodIsDecemberOfIncomeYear()
    {
        var filing = MakeFiling(incomeDate: new DateOnly(2024, 12, 31), deadline: new DateOnly(2025, 1, 30));
        var root = ParseRoot(_sut.Serialize(filing, MakeProfile(), string.Empty).Value);

        root.Descendants(Ns1 + "ObracunskiPeriod").Single().Value.Should().Be("2024-12");
    }

    [Fact]
    public void Serialize_IncomeDec31_DeadlineIsInNextYear()
    {
        var filing = MakeFiling(incomeDate: new DateOnly(2024, 12, 31), deadline: new DateOnly(2025, 1, 30));
        var root = ParseRoot(_sut.Serialize(filing, MakeProfile(), string.Empty).Value);

        root.Element(Ns1 + "PodaciOPrijavi")!.Element(Ns1 + "DatumDospelostiObaveze")!.Value
            .Should().Be("2025-01-30");
    }

    // ── OS culture must not change the submitted XML (#225) ──────────────────
    // th-TH (Buddhist), ar-SA (Umm al-Qura) and fa-IR (Persian) default to non-Gregorian calendars:
    // formatted with the current culture, 2026-03-15 becomes 2569-03-15, 1447-09-26 or 1404-12-24.

    public static TheoryData<string> OsCultures =>
        new() { "ar-SA", "fa-IR", "th-TH", "sr-Latn-RS", "en-US" };

    [Theory]
    [MemberData(nameof(OsCultures))]
    public void Serialize_UnderOsCulture_DatumOstvarivanjaPrihodaIsGregorianIso(string culture)
    {
        using var _ = new CultureScope(culture);
        var filing = MakeFiling(incomeDate: new DateOnly(2026, 3, 15), deadline: new DateOnly(2026, 4, 14));

        var root = ParseRoot(_sut.Serialize(filing, MakeProfile(), string.Empty).Value);

        root.Element(Ns1 + "PodaciOPrijavi")!.Element(Ns1 + "DatumOstvarivanjaPrihoda")!.Value
            .Should().Be("2026-03-15");
    }

    [Theory]
    [MemberData(nameof(OsCultures))]
    public void Serialize_UnderOsCulture_ObracunskiPeriodIsGregorianYearMonth(string culture)
    {
        using var _ = new CultureScope(culture);
        var filing = MakeFiling(incomeDate: new DateOnly(2026, 3, 15), deadline: new DateOnly(2026, 4, 14));

        var root = ParseRoot(_sut.Serialize(filing, MakeProfile(), string.Empty).Value);

        root.Element(Ns1 + "PodaciOPrijavi")!.Element(Ns1 + "ObracunskiPeriod")!.Value
            .Should().Be("2026-03");
    }

    [Theory]
    [MemberData(nameof(OsCultures))]
    public void Serialize_UnderOsCulture_DatumDospelostiObavezeIsGregorianIso(string culture)
    {
        using var _ = new CultureScope(culture);
        var filing = MakeFiling(incomeDate: new DateOnly(2026, 3, 15), deadline: new DateOnly(2026, 4, 14));

        var root = ParseRoot(_sut.Serialize(filing, MakeProfile(), string.Empty).Value);

        root.Element(Ns1 + "PodaciOPrijavi")!.Element(Ns1 + "DatumDospelostiObaveze")!.Value
            .Should().Be("2026-04-14");
    }

    [Theory]
    [MemberData(nameof(OsCultures))]
    public void Serialize_UnderOsCultureDeadlineInNextYear_DatumDospelostiObavezeIsGregorianIso(string culture)
    {
        using var _ = new CultureScope(culture);
        var filing = MakeFiling(incomeDate: new DateOnly(2026, 12, 15), deadline: new DateOnly(2027, 1, 14));

        var root = ParseRoot(_sut.Serialize(filing, MakeProfile(), string.Empty).Value);

        root.Element(Ns1 + "PodaciOPrijavi")!.Element(Ns1 + "DatumDospelostiObaveze")!.Value
            .Should().Be("2027-01-14");
    }

    [Theory]
    [InlineData("sr-Latn-RS")] // decimal separator ','
    [InlineData("ar-SA")]      // decimal separator '٫' (U+066B)
    public void Serialize_UnderDecimalCommaCulture_BrutoPrihodUsesDotSeparator(string culture)
    {
        using var _ = new CultureScope(culture);
        var filing = MakeFiling(grossIncome: 1234567.5m);

        var root = ParseRoot(_sut.Serialize(filing, MakeProfile(), string.Empty).Value);

        root.Descendants(Ns1 + "BrutoPrihod").First().Value.Should().Be("1234567.50");
    }
}
