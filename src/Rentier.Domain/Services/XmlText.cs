using System.Xml;

namespace Rentier.Domain.Services;

/// <summary>
/// The XML 1.0 character rule shared by saving free text and by PP-OPO XML export.
/// </summary>
public static class XmlText
{
    /// <summary>
    /// Zero-based index of the first UTF-16 code unit outside the XML 1.0 character set, or -1.
    /// A surrogate is accepted only as part of a valid high-low pair.
    /// </summary>
    public static int IndexOfInvalidCharacter(string text)
    {
        var index = 0;
        while (index < text.Length)
        {
            if (XmlConvert.IsXmlChar(text[index]))
                index++;
            else if (index + 1 < text.Length && XmlConvert.IsXmlSurrogatePair(text[index + 1], text[index]))
                index += 2;
            else
                return index;
        }
        return -1;
    }
}
