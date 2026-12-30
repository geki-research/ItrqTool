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
    [InlineData("""{"\ud83d": 1, "a": 2}""")]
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

    // The files are read without regard to upper and lower case.
    [Fact]
    public void NamesThatDifferOnlyInCase_AreADuplicate()
    {
        const string json = """{"name": "A", "tasks": [], "Name": "B"}""";

        var dup = JsonDuplicateKeys.Find(json)!;

        dup.Path.Should().Be("$['Name']");
        dup.Offset.Should().Be(json.IndexOf("\"Name\"", StringComparison.Ordinal));
        dup.Message.Should().Contain("\"Name\"").And.Contain("(as \"name\"; upper and lower case count as equal)");
    }

    // Half of an escaped emoji is valid JSON syntax; the names after it are still checked.
    [Theory]
    [InlineData("""{"\ud83d": 1, "a": 2, "a": 3}""", "$['a']")]
    [InlineData("""{"\ud83d": 1, "\ud83d": 2}""", null)]
    public void ALoneSurrogateInAName_DoesNotStopTheCheck(string json, string? path)
    {
        var dup = JsonDuplicateKeys.Find(json);

        dup.Should().NotBeNull();
        if (path is not null) dup!.Path.Should().Be(path);
    }

    // A workflow's input and output names keep their case, so these are two; the same spelling twice is not.
    [Theory]
    [InlineData("""{"outputs": {"report": "a", "Report": "b"}}""", null)]
    [InlineData("""{"inputs": {"report": "a", "Report": "b"}}""", null)]
    [InlineData("""{"outputs": {"report": "a", "report": "b"}}""", "$['outputs']['report']")]
    [InlineData("""{"parameters": {"report": "a", "Report": "b"}}""", "$['parameters']['Report']")]
    public void InputAndOutputNames_AreComparedWithTheirCase(string json, string? path) =>
        JsonDuplicateKeys.Find(json)?.Path.Should().Be(path);
}
