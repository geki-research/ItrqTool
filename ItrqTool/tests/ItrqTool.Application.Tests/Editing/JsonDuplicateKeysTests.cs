using FluentAssertions;
using Xunit;
using ItrqTool.Application.Editing;

namespace ItrqTool.Application.Tests.Editing;

public sealed class JsonDuplicateKeysTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("""{"a": 1, "b": {"a": 2}, "c": [{"a": 3}, {"a": 4}]}""")]
    [InlineData("""[1, 2, 3]""")]
    [InlineData("""{"A": 1, "a": 2}""")]
    public void NoDuplicate_ReturnsNull(string json)
    {
        JsonDuplicateKeys.Find(json).Should().BeNull();
    }

    [Fact]
    public void TopLevelDuplicate_PointsAtTheSecondName()
    {
        const string json = """{"sheetName": "A", "sheetName": "B"}""";

        var dup = JsonDuplicateKeys.Find(json);

        dup.Should().NotBeNull();
        dup!.Path.Should().Be("$['sheetName']");
        dup.Offset.Should().Be(json.LastIndexOf("\"sheetName\"", StringComparison.Ordinal));
        dup.Message.Should().Contain("\"sheetName\"").And.Contain("only the last value counts");
    }

    [Fact]
    public void NestedDuplicate_InAnArrayElement_HasTheFullPath()
    {
        const string json = """{"tasks": [{"id": "a"}, {"id": "b", "type": "X", "id": "c"}]}""";

        var dup = JsonDuplicateKeys.Find(json);

        dup!.Path.Should().Be("$['tasks'][1]['id']");
        JsonPathLocator.Find(json, JsonPathLocator.Parent(dup.Path)!).Should().Be(json.IndexOf("{\"id\": \"b\"", StringComparison.Ordinal));
    }

    [Fact]
    public void OffsetCountsCharacters_NotUtf8Bytes()
    {
        const string json = "{\"ä\": \"€\", \"x\": 1, \"x\": 2}";

        JsonDuplicateKeys.Find(json)!.Offset.Should().Be(json.LastIndexOf("\"x\"", StringComparison.Ordinal));
    }

    [Fact]
    public void QuoteInName_IsEscapedInThePath()
    {
        JsonDuplicateKeys.Find("""{"it's": 1, "it's": 2}""")!.Path.Should().Be(@"$['it\'s']");
    }

    [Fact]
    public void ASyntaxErrorBeforeAnyDuplicate_ReturnsNull()
    {
        JsonDuplicateKeys.Find("""{"a": 1,, "a": 2}""").Should().BeNull();
    }
}
