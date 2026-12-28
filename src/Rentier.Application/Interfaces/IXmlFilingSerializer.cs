using Rentier.Application.Common;
using Rentier.Domain.Entities;

namespace Rentier.Application.Interfaces;

/// <summary>
/// Serializes a PP-OPO filing and taxpayer context into a UTF-8 XML byte array
/// conforming to the ePorezi PP-OPO schema.
/// Output is UTF-8 with XML declaration and no BOM.
/// If <paramref name="paymentNotes"/> is null, it is treated as <see cref="string.Empty"/> defensively.
/// </summary>
public interface IXmlFilingSerializer
{
    /// <summary>
    /// Returns the serialized XML bytes for the given filing context, or a failure if the filing cannot be serialized.
    /// Never throws for any text in the profile or the notes: a character XML 1.0 cannot carry is reported as the
    /// field's <c>FILING_EXPORT_INVALID_CHARACTER_*</c> failure, and text is never stripped or altered.
    /// </summary>
    /// <param name="filing">The filing aggregate root.</param>
    /// <param name="profile">The taxpayer profile (must not be null).</param>
    /// <param name="paymentNotes">Importer payment notes; empty string if unavailable.</param>
    Result<byte[], Error> Serialize(Filing filing, TaxpayerProfile profile, string paymentNotes);
}
