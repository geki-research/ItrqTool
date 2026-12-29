using FluentAssertions;
using Xunit;
using ItrqTool.Tasks.ControlLevelQuestionDiff;
using ItrqTool.Tasks.GeneralDataDiff;
using ItrqTool.Tasks.RiskLevelQuestionDiff;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.Tests.Shared;

public sealed class DiffLayoutFileTests
{
    private static string ErrorOf<T>(string json) where T : class, IDiffLayout
        => FluentActions.Invoking(() => DiffLayoutFile.Parse<T>(json, "layout.json"))
            .Should().Throw<FormatException>().Which.Message;

    [Fact]
    public void AdditionalColumns_AreRead()
    {
        var layout = DiffLayoutFile.Parse<RiskLevelQuestionsConfig>(
            """{"sheetName":"Q","additionalColumns":{"materialChange":"F","overallRiskLevel":"g"}}""", "layout.json")!;

        layout.AdditionalColumns.Should().Equal(new Dictionary<string, string>
            { ["materialChange"] = "F", ["overallRiskLevel"] = "g" });
        DiffLayoutFile.AllColumns(layout).Should().Equal("B", "C", "D", "E", "F", "G");
    }

    [Theory]
    [InlineData("""{"inputColumn":"H"}""", "H")]
    [InlineData("""{"answerColumn":"H"}""", "H")]
    [InlineData("""{}""", "D")]
    public void Rlq_InputColumnIsAnotherNameForAnswerColumn(string json, string expected)
        => DiffLayoutFile.Parse<RiskLevelQuestionsConfig>(json, "layout.json")!.AnswerColumn.Should().Be(expected);

    [Fact]
    public void Rlq_BothNamesGiven_IsAnError()
        => ErrorOf<RiskLevelQuestionsConfig>("""{"inputColumn":"H","answerColumn":"K"}""")
            .Should().Contain("answerColumn and inputColumn");

    [Fact]
    public void UnknownFields_AreAllNamed_WithTheFileAndTheKnownOnes()
        => ErrorOf<ControlLevelQuestionsConfig>("""{"sheetName":"Q","answerColumn":"D","foo":1}""")
            .Should().Contain("layout.json").And.Contain("'answerColumn', 'foo'").And.Contain("inputColumn");

    [Fact]
    public void ComputedProperties_AreNotKnownFields()
        => ErrorOf<GeneralDataConfig>("""{"parsedSections":[]}""").Should().Contain("'parsedSections'");

    [Theory]
    [InlineData("""{"textColumn":"C","additionalColumns":{"x":"c"}}""", "column C is named more than once: textColumn, additionalColumns.x")]
    [InlineData("""{"textColumn":"C","textColumn":"D"}""", "'textColumn' given more than once")]
    [InlineData("""{"additionalColumns":{"x":"E","X":"F"}}""", "more than once")]
    [InlineData("""{"additionalColumns":{"x":"E5"}}""", "additionalColumns.x must be a column letter, but is 'E5'")]
    [InlineData("""{"additionalColumns":{"x":"XFE"}}""", "must be a column letter")]
    [InlineData("""{"additionalColumns":{"x":null}}""", "must be a column letter")]
    [InlineData("""{"additionalColumns":{" ":"E"}}""", "without a name")]
    [InlineData("""{"additionalColumns":{"answer":"E"}}""", "cannot use the name 'answer'")]
    [InlineData("""{"inputColumn":""}""", "inputColumn must be a column letter")]
    public void WrongColumns_AreErrors(string json, string expected)
        => ErrorOf<ControlLevelQuestionsConfig>(json).Should().Contain(expected);

    [Fact]
    public void AdditionalColumnsNull_CountsAsNone()
        => DiffLayoutFile.Parse<ControlLevelQuestionsConfig>("""{"additionalColumns":null}""", "layout.json")!
            .AdditionalColumns.Should().BeEmpty();

    [Fact]
    public void JsonNull_ReturnsNull()
        => DiffLayoutFile.Parse<GeneralDataConfig>("null", "layout.json").Should().BeNull();

    [Fact]
    public void PairAdditionalColumns_ByName_AndReportsTheRest()
    {
        var previous = new ControlLevelQuestionsConfig
            { AdditionalColumns = new Dictionary<string, string> { ["strengths"] = "e", ["old"] = "F" } };
        var current = new ControlLevelQuestionsConfig
            { AdditionalColumns = new Dictionary<string, string> { ["Strengths"] = "G", ["new"] = "H" } };
        var notices = new List<string>();

        DiffSheetReader.PairAdditionalColumns(previous, current, notices).Should().Equal("strengths");

        notices.Should().HaveCount(2);
        notices[0].Should().Contain("previous layout file").And.Contain("old (F)");
        notices[1].Should().Contain("current layout file").And.Contain("new (H)");
    }

    [Fact]
    public void AColumnThatOnlyClashesWithADefault_IsAccepted()
    {
        FluentActions.Invoking(() => DiffLayoutFile.Parse<GeneralDataConfig>("""{"answerColumns":["D","E","F","G"]}""", "x"))
            .Should().NotThrow("the file never named an explanation column");
        FluentActions.Invoking(() => DiffLayoutFile.Parse<RiskLevelQuestionsConfig>("""{"textColumn":"B"}""", "x")).Should().NotThrow();
        ErrorOf<RiskLevelQuestionsConfig>("""{"textColumn":"B","numberColumn":"B"}""").Should().Contain("column B is named more than once");
        ErrorOf<RiskLevelQuestionsConfig>("""{"inputColumn":"E","explanationColumn":"E"}""").Should().Contain("inputColumn, explanationColumn");
        ErrorOf<RiskLevelQuestionsConfig>("""{"additionalColumns":{"x":"E"}}""").Should().Contain("explanationColumn (default), additionalColumns.x");
    }
}
