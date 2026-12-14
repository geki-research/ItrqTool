using System.Text.Json.Nodes;
using FluentAssertions;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralData;

public sealed class GdAllowedEmptyAnswersTests
{
    private static readonly WorksheetSchemaRef GdV02 = new("gd", "v02");

    private static JsonObject Valid(string version = "v02") => new()
    {
        ["questionnaire"] = "gd",
        ["version"] = version,
        ["allowedEmptyAnswers"] = JsonNode.Parse("""
            [ { "answer": "G-ST-05:A-02", "reason": "sum of A-01 and A-03" },
              { "answer": " G-OV-03 " } ]
            """),
    };

    private static Action Loading(JsonObject json, WorksheetSchemaRef structure) =>
        () => GdAllowedEmptyAnswers.Load(json.ToJsonString(), structure);

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void ValidList_Loads_WithTrimmedKeys(string version)
    {
        var list = GdAllowedEmptyAnswers.Load(Valid(version).ToJsonString(), new WorksheetSchemaRef("gd", version));

        list.Keys.Should().BeEquivalentTo(["G-ST-05:A-02", "G-OV-03"]);
        list.AllowedEmptyAnswers![0]!.Reason.Should().Be("sum of A-01 and A-03");
        list.AllowedEmptyAnswers![1]!.Reason.Should().BeNull("a reason is optional");
    }

    [Fact]
    public void EmptyList_IsValid()
    {
        var json = Valid();
        json["allowedEmptyAnswers"] = new JsonArray();

        GdAllowedEmptyAnswers.Load(json.ToJsonString(), GdV02).Keys.Should().BeEmpty();
    }

    [Theory]
    [InlineData("questionnaire-rlq", "questionnaire must be 'gd' to match the structure file (found 'rlq').")]
    [InlineData("version-v01",       "version must be 'v02' to match the structure file (found 'v01').")]
    [InlineData("version-missing",   "version must be 'v02' to match the structure file (found nothing).")]
    [InlineData("list-missing",      "allowedEmptyAnswers is required (use [] for none).")]
    [InlineData("answer-blank",      "allowedEmptyAnswers[0].answer must not be empty.")]
    [InlineData("answer-missing",    "allowedEmptyAnswers[0].answer must not be empty.")]
    [InlineData("answer-3-segments", "allowedEmptyAnswers[0].answer 'Q1:A-01:E-01' must be 'questionId' or 'questionId:answerId'.")]
    [InlineData("answer-blank-segment", "allowedEmptyAnswers[0].answer 'Q1:' must be 'questionId' or 'questionId:answerId'.")]
    [InlineData("answer-inner-space", "allowedEmptyAnswers[0].answer 'Q1 : A-01' must be 'questionId' or 'questionId:answerId'.")]
    [InlineData("duplicate",         "allowedEmptyAnswers lists 'G-OV-03' more than once.")]
    public void InvalidList_IsRejectedWithItsReason(string mutation, string expected)
    {
        var json = Valid();
        var list = json["allowedEmptyAnswers"]!.AsArray();
        switch (mutation)
        {
            case "questionnaire-rlq":    json["questionnaire"] = "rlq"; break;
            case "version-v01":          json["version"] = "v01"; break;
            case "version-missing":      json.Remove("version"); break;
            case "list-missing":         json.Remove("allowedEmptyAnswers"); break;
            case "answer-blank":         list[0]!["answer"] = " "; break;
            case "answer-missing":       list[0]!.AsObject().Remove("answer"); break;
            case "answer-3-segments":    list[0]!["answer"] = "Q1:A-01:E-01"; break;
            case "answer-blank-segment": list[0]!["answer"] = "Q1:"; break;
            case "answer-inner-space":   list[0]!["answer"] = "Q1 : A-01"; break;
            case "duplicate":            list.Add(new JsonObject { ["answer"] = "G-OV-03" }); break;
            default: throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        Loading(json, GdV02).Should().Throw<ConfigException>().Which.Message.Should().Contain(expected);
    }

    [Theory]
    [InlineData("top-level")]
    [InlineData("entry")]
    public void UnknownProperty_IsRejectedByStrictLoading(string where)
    {
        var json = Valid();
        if (where == "top-level") json["column"] = "H";
        else json["allowedEmptyAnswers"]![0]!["column"] = "H";

        Loading(json, GdV02).Should().Throw<ConfigException>()
            .Which.Message.Should().StartWith("Configuration could not be parsed:");
    }

    [Fact]
    public void NotIn_ReturnsListedAnswersMissingFromTheTemplate_InFileOrder()
    {
        var list = GdAllowedEmptyAnswers.Load(Valid().ToJsonString(), GdV02);

        list.NotIn(["G-OV-03", "G-ST-05:A-01"]).Should().Equal("G-ST-05:A-02");
        list.NotIn(["G-OV-03", "G-ST-05:A-02"]).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Q1", null,   "Q1")]
    [InlineData("Q1", "A-01", "Q1:A-01")]
    public void AnswerKey_IsQidOrQidColonAnswerId(string qid, string? answerId, string expected)
    {
        GdAllowedEmptyAnswers.AnswerKey(qid, answerId).Should().Be(expected);
    }

    [Theory]
    [InlineData("Q1", null,   null,  true)]    // listed, blank
    [InlineData("Q2", "A-02", "  ",  true)]
    [InlineData("Q1", null,   "5",   false)]   // listed but filled: validated as usual
    [InlineData("Q2", "A-01", null,  false)]   // blank but not listed
    [InlineData("Q2", null,   null,  false)]   // a bare qid does not match qid:answerId
    public void IsAllowedBlank_OnlyForAListedAnswerThatIsBlank(
        string qid, string? answerId, string? value, bool expected)
    {
        var listed = new HashSet<string>(StringComparer.Ordinal) { "Q1", "Q2:A-02" };

        GdAllowedEmptyAnswers.IsAllowedBlank(listed, qid, answerId, value).Should().Be(expected);
        GdAllowedEmptyAnswers.IsAllowedBlank(null, qid, answerId, value).Should().BeFalse("there is no list");
    }
}
