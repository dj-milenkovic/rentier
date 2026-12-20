using System.Text;
using FluentAssertions;
using Xunit;

namespace Rentier.CommentLint.Tests;

public class FileTextTests
{
    [Fact]
    public void Read_InvalidUtf8_ThrowsInvalidSource()
    {
        byte[] bytes = [.. "var s = \""u8, 0xE8, .. "\";"u8];

        var act = () => FileText.Decode(bytes, "src/C.cs");

        act.Should().Throw<InvalidSourceException>().WithMessage("*src/C.cs*");
    }

    [Fact]
    public void Read_ValidUtf8WithBom_DecodesAndRemembersBom()
    {
        byte[] bytes = [.. Encoding.UTF8.GetPreamble(), .. "var s = \"č\";"u8];

        var file = FileText.Decode(bytes, "src/C.cs");

        file.HasBom.Should().BeTrue();
        file.Text.Should().Be("var s = \"č\";");
    }
}
