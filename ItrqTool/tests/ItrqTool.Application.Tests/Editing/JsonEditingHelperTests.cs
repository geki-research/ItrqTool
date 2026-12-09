using FluentAssertions;
using Xunit;
using ItrqTool.Application.Editing;

namespace ItrqTool.Application.Tests.Editing;

public sealed class JsonSyntaxTests
{
    [Fact]
    public void ValidJson_HasNoError() => JsonSyntax.Check("{ \"a\": [1, 2, {\"b\": null}] }").Should().BeNull();

    [Fact]
    public void Empty_IsAnError() => JsonSyntax.Check("  \n").Should().NotBeNull();

    [Fact]
    public void TrailingComma_IsRejected_WithPosition()
    {
        var error = JsonSyntax.Check("{\n  \"a\": 1,\n}");

        error.Should().NotBeNull();
        error!.Line.Should().Be(3);
        error.Column.Should().Be(1);
        error.Offset.Should().Be(12);
    }

    [Fact]
    public void Comment_IsRejected() => JsonSyntax.Check("{ // c\n \"a\": 1 }").Should().NotBeNull();

    [Fact]
    public void TextAfterTheValue_IsRejected() => JsonSyntax.Check("{} {}").Should().NotBeNull();

    [Fact]
    public void Column_CountsCharactersNotBytes()
    {
        // "äö" is 4 UTF-8 bytes but 2 characters: the error (x) is at character column 14.
        var error = JsonSyntax.Check("{ \"a\": \"äö\", x }");

        error.Should().NotBeNull();
        error!.Line.Should().Be(1);
        error.Column.Should().Be(14);
        "{ \"a\": \"äö\", x }"[error.Offset].Should().Be('x');
    }

    [Fact]
    public void Message_DoesNotCarryThePathSuffix()
    {
        var error = JsonSyntax.Check("{\"a\" 1}");

        error!.Message.Should().NotContain("LineNumber").And.NotContain("Path:");
    }
}

public sealed class JsonStringAtCaretTests
{
    private const string Doc = "{ \"inputManifest\": \"sample-data/x.json\", \"list\": [\"a\\\\b\", \"c\"] }";

    [Fact]
    public void CaretInsideValue_FindsStringAndOwner()
    {
        var hit = JsonStringAtCaret.Find(Doc, Doc.IndexOf("sample", StringComparison.Ordinal) + 3);

        hit.Should().NotBeNull();
        hit!.Value.Should().Be("sample-data/x.json");
        hit.PropertyName.Should().Be("inputManifest");
        hit.IsPropertyName.Should().BeFalse();
        Doc.Substring(hit.Start, hit.Length).Should().Be("\"sample-data/x.json\"");
    }

    [Fact]
    public void CaretAtTheQuotes_CountsAsInside()
    {
        var start = Doc.IndexOf("\"sample", StringComparison.Ordinal);
        var end = start + "\"sample-data/x.json\"".Length;

        JsonStringAtCaret.Find(Doc, start).Should().NotBeNull();
        JsonStringAtCaret.Find(Doc, end).Should().NotBeNull();
        JsonStringAtCaret.Find(Doc, end + 1).Should().BeNull(because: "the comma is outside");
    }

    [Fact]
    public void PropertyName_IsFlagged()
    {
        var hit = JsonStringAtCaret.Find(Doc, 4);

        hit!.IsPropertyName.Should().BeTrue();
        hit.Value.Should().Be("inputManifest");
    }

    [Fact]
    public void Escapes_AreUnescaped_AndArrayElementsKeepTheArrayProperty()
    {
        var hit = JsonStringAtCaret.Find(Doc, Doc.IndexOf("a\\\\b", StringComparison.Ordinal) + 1);

        hit!.Value.Should().Be("a\\b");
        hit.PropertyName.Should().Be("list");
    }

    [Fact]
    public void OutsideAnyString_ReturnsNull() => JsonStringAtCaret.Find(Doc, 1).Should().BeNull();

    [Fact]
    public void Escape_EscapesBackslashAndQuote() =>
        JsonStringAtCaret.Escape("C:\\a\\\"b\"").Should().Be("C:\\\\a\\\\\\\"b\\\"");
}

public sealed class JsonReviewFixTests
{
    [Fact]
    public void LoneSurrogate_InAString_DoesNotThrow()
    {
        var text = "{ \"a\": \"x\uD800y\" }";
        var hit = JsonStringAtCaret.Find(text, text.IndexOf('y'));

        hit.Should().NotBeNull();
        JsonPathLocator.Find("{ \"k\uD800\": 1, \"b\": 2 }", "$.b").Should().NotBeNull();
    }

    [Fact]
    public void UnterminatedString_DoesNotHideLaterStrings()
    {
        const string text = "{\r\n \"a\": \"x,\r\n \"b\": \"path\"\r\n}";
        var hit = JsonStringAtCaret.Find(text, text.IndexOf("path", StringComparison.Ordinal) + 1);

        hit.Should().NotBeNull();
        hit!.Value.Should().Be("path");
    }
}

public sealed class PathInsertionTests
{
    [Fact]
    public void Selection_IsReplaced_ByAQuotedString()
    {
        const string text = "{ \"a\": XXX }";
        var edit = PathInsertion.Compute(text, text.IndexOf("XXX", StringComparison.Ordinal), 3, @"C:\data\f.json");

        edit!.ApplyTo(text).Should().Be("{ \"a\": \"C:\\\\data\\\\f.json\" }");
    }

    [Fact]
    public void SelectionInsideAString_IsReplacedByTheEscapedPathOnly()
    {
        const string text = "{ \"a\": \"old\" }";
        var edit = PathInsertion.Compute(text, text.IndexOf("old", StringComparison.Ordinal), 3, @"C:\data");

        edit!.ApplyTo(text).Should().Be("{ \"a\": \"C:\\\\data\" }");
    }

    [Fact]
    public void SelectionOfTheWholeLiteral_IsReplacedByAQuotedString()
    {
        const string text = "{ \"a\": \"old\" }";
        var edit = PathInsertion.Compute(text, text.IndexOf("\"old\"", StringComparison.Ordinal), 5, @"C:\data");

        edit!.ApplyTo(text).Should().Be("{ \"a\": \"C:\\\\data\" }");
    }

    [Fact]
    public void CaretInsideAString_ReplacesTheContent()
    {
        const string text = "{ \"a\": \"old/path.json\" }";
        var edit = PathInsertion.Compute(text, text.IndexOf("path", StringComparison.Ordinal), 0, @"D:\new\x.json");

        edit!.ApplyTo(text).Should().Be("{ \"a\": \"D:\\\\new\\\\x.json\" }");
    }

    [Fact]
    public void CaretOutsideAString_InsertsAQuotedString()
    {
        const string text = "[ ]";
        var edit = PathInsertion.Compute(text, 2, 0, @"C:\x");

        edit!.ApplyTo(text).Should().Be("[ \"C:\\\\x\"]");
    }

    [Fact]
    public void UncPath_KeepsBothLeadingBackslashes_EscapedFourTimes()
    {
        var edit = PathInsertion.Compute("", 0, 0, @"\\server\share\f.json");

        edit!.Replacement.Should().Be("\"\\\\\\\\server\\\\share\\\\f.json\"");
    }

    [Fact]
    public void PathWithAQuote_IsEscaped()
    {
        var edit = PathInsertion.Compute("", 0, 0, "C:\\a\"b");

        edit!.Replacement.Should().Be("\"C:\\\\a\\\"b\"");
    }

    [Fact]
    public void CaretInAPropertyName_DoesNotReplaceTheName()
    {
        const string text = "{ \"name\": 1 }";
        var edit = PathInsertion.Compute(text, 4, 0, "x");

        edit.Should().BeNull();
    }

    [Fact]
    public void CaretJustAfterTheKeysClosingQuote_InsertsNothing()
    {
        const string text = "{ \"name\": 1 }";
        PathInsertion.Compute(text, text.IndexOf("name", StringComparison.Ordinal) + 5, 0, "x").Should().BeNull();
    }

    [Fact]
    public void SelectionInAPropertyName_InsertsNothing()
    {
        const string text = "{ \"name\": 1 }";
        PathInsertion.Compute(text, text.IndexOf("name", StringComparison.Ordinal), 2, "x").Should().BeNull();
    }
}

public sealed class JsonPathLocatorTests
{
    private const string Doc = "{\n  \"packages\": [\n    { \"entity\": \"A\" },\n    { \"entity\": \"B\", \"headerRow\": 7 }\n  ],\n  \"odd name\": { \"x\": true }\n}";

    [Theory]
    [InlineData("$", 0)]
    [InlineData("$.packages", 16)]
    public void FindsTheValueStart(string path, int expected) => JsonPathLocator.Find(Doc, path).Should().Be(expected);

    [Fact]
    public void FindsNestedArrayPaths()
    {
        var offset = JsonPathLocator.Find(Doc, "$.packages[1].headerRow");

        offset.Should().NotBeNull();
        Doc[offset!.Value].Should().Be('7');
    }

    [Fact]
    public void FindsQuotedNames()
    {
        var offset = JsonPathLocator.Find(Doc, "$['odd name'].x");

        Doc[offset!.Value].Should().Be('t');
    }

    [Theory]
    [InlineData("$.nothing")]
    [InlineData("$.packages[5]")]
    [InlineData("$.packages[0].headerRow")]
    [InlineData("packages")]
    public void MissingOrMalformedPath_ReturnsNull(string path) => JsonPathLocator.Find(Doc, path).Should().BeNull();

    [Fact]
    public void Parent_DropsTheLastSegment()
    {
        JsonPathLocator.Parent("$.packages[1].headerRow").Should().Be("$['packages'][1]");
        JsonPathLocator.Parent("$.a").Should().Be("$");
        JsonPathLocator.Parent("$").Should().BeNull();
    }
}
