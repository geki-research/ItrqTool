using FluentAssertions;
using ItrqTool.Tasks.GeneralData;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralData;

public sealed class GdWhitespaceGlyphsTests
{
    [Theory]
    [InlineData("a b", "a·b")]
    [InlineData("a\tb", "a→b")]
    [InlineData("a\u00A0b", "a°b")]
    [InlineData("a\r\nb", "a¬b")]      // CRLF is one break
    [InlineData("a\rb", "a¬b")]
    [InlineData("a\nb", "a¬b")]
    [InlineData("a\n\nb", "a¬¬b")]
    [InlineData("a\u2028b", "a¬b")]    // line separator
    [InlineData("a\u2009b", "a¤b")]    // thin space
    [InlineData("a\u202Fb", "a¤b")]    // narrow no-break space
    [InlineData("a\u3000b", "a¤b")]    // ideographic space
    [InlineData(" a ", "·a·")]         // leading/trailing made visible
    [InlineData("a​b", "a​b")] // zero-width space is not whitespace: unchanged
    [InlineData("", "")]
    public void Show_ReplacesWhitespaceWithGlyphs(string text, string expected) =>
        GdWhitespaceGlyphs.Show(text).Should().Be(expected);
}
