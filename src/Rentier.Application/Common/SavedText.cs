using System.Globalization;
using Rentier.Domain.Services;

namespace Rentier.Application.Common;

internal static class SavedText
{
    /// <summary>
    /// Null when <paramref name="text"/> is null or can be written to a PP-OPO XML file; otherwise an
    /// error whose message names the code point and position, never the (personal) text.
    /// </summary>
    public static Error? Validate(string? text, string code, string fieldName)
    {
        if (text is null)
            return null;

        var index = XmlText.IndexOfInvalidCharacter(text);
        return index < 0
            ? null
            : new Error(code, string.Create(
                CultureInfo.InvariantCulture,
                $"The {fieldName} contains U+{(int)text[index]:X4} at position {index + 1}, which a PP-OPO XML file cannot hold."));
    }
}
