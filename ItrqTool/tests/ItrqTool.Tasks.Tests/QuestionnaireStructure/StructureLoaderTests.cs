using System.Text.Json.Nodes;
using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireStructure;

public sealed class StructureLoaderTests
{
    private static JsonObject Columns(params string[] roleLetters)
    {
        var columns = new JsonObject();
        foreach (var entry in roleLetters)
        {
            var (role, letter) = (entry.Split(':')[0], entry.Split(':')[1]);
            columns[role] = new JsonObject { ["column"] = letter, ["header"] = $"{role} header" };
        }
        return columns;
    }

    private static readonly string[] ClqV01Roles =
        ["text:D", "guidance:E", "previousAnswer:F", "previousExplanation:G", "answer:H", "strengths:I",
         "weaknesses:J", "providedBy:M", "xrefId:N"];

    private static JsonObject Clq(string version = "v01")
    {
        var roles = version == "v02"
            ? ClqV01Roles.Where(r => !r.StartsWith("providedBy") && !r.StartsWith("xrefId"))
                .Concat(["answerStability:K", "providedBy:N", "xrefId:O"]).ToArray()
            : ClqV01Roles;
        return new JsonObject
        {
            ["questionnaire"] = "clq", ["version"] = version, ["formatVersion"] = 1,
            ["sheetName"] = "IT Risk Control Self-Assessment", ["headerRow"] = 2,
            ["columns"] = Columns(roles),
            ["chapters"] = JsonNode.Parse("""[ { "row": 4, "expectedName": "Chapter A" } ]"""),
            ["sections"] = JsonNode.Parse("""
                [ { "headerRow": 5, "firstDataRow": 6, "lastDataRow": 9, "expectedName": "Section 1" },
                  { "headerRow": 10, "firstDataRow": 11, "lastDataRow": 12, "expectedName": "Section 2" } ]
                """),
        };
    }

    private static JsonObject Rlq(string questionnaire = "rlq", string version = "v01")
    {
        var roles = new List<string>
        {
            "questionNumber:C", "text:D", "guidance:E", "requestedType:F", "previousAnswer:G", "answer:H",
            "requestedExplanation:I", "previousExplanation:J", "currentExplanation:K", "materialChange:L",
            "providedBy:O", "xrefId:Q",
        };
        if (version == "v02") roles.Add("howExplanation:M");
        if (questionnaire == "rlq-ed")
            roles.AddRange(["previousAnswerHolding:S", "previousAnswerEboe:T", "answerHolding:U", "answerEboe:V"]);
        return new JsonObject
        {
            ["questionnaire"] = questionnaire, ["version"] = version, ["formatVersion"] = 1,
            ["sheetName"] = "IT Risk Level Questions", ["headerRow"] = 2,
            ["columns"] = Columns([.. roles]),
            ["sections"] = JsonNode.Parse("""[ { "headerRow": 3, "firstDataRow": 4, "lastDataRow": 21, "expectedName": "IT security risk" } ]"""),
        };
    }

    private static Action LoadingClq(JsonObject json, string? version = null) =>
        () => ClqStructureLoader.Load(json.ToJsonString(), version);

    private static Action LoadingRlq(JsonObject json, string? version = null) =>
        () => RlqStructureLoader.Load(json.ToJsonString(), version);

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void Clq_ValidFile_LoadsWithAnyVersion_AndLaysOutChaptersAndSections(string version)
    {
        var s = ClqStructureLoader.Load(Clq(version).ToJsonString());

        s.SchemaRef.Should().Be(new ItrqTool.Tasks.WorksheetStructure.WorksheetSchemaRef("clq", version));
        var layout = s.ToLayout();
        layout.QuestionTextColumn.Should().Be("D");
        layout.Chapters.Should().ContainSingle().Which.RowNumber.Should().Be(4);
        layout.Sections.Select(x => (x.SectionRow, x.FirstQuestionRow, x.LastQuestionRow))
            .Should().Equal((5, 6, 9), (10, 11, 12));
        s.NameExpectations().Select(e => (e.Row, e.Kind)).Should().Equal((4, "chapter"), (5, "section"), (10, "section"));
    }

    [Theory]
    [InlineData("rlq", "v01")]
    [InlineData("rlq", "v02")]
    [InlineData("rlq-ed", "v01")]
    [InlineData("rlq-ed", "v02")]
    public void Rlq_ValidFile_Loads(string questionnaire, string version)
    {
        var s = RlqStructureLoader.Load(Rlq(questionnaire, version).ToJsonString(), version);

        s.IsEd.Should().Be(questionnaire == "rlq-ed");
        s.ToLayout().Chapters.Should().BeEmpty();
        s.ToWorksheetSchema().Columns.Should().HaveCount(s.IsEd ? 16 + (version == "v02" ? 1 : 0) : 12 + (version == "v02" ? 1 : 0));
    }

    [Fact]
    public void ExpectedVersion_PinsTheVersion()
    {
        LoadingClq(Clq("v01"), "v02").Should().Throw<ConfigException>().WithMessage("*version must be 'v02'*");
        LoadingRlq(Rlq("rlq", "v02"), "v01").Should().Throw<ConfigException>().WithMessage("*version must be 'v01'*");
    }

    [Fact]
    public void UnknownVersion_OrQuestionnaire_IsRejected()
    {
        var clq = Clq(); clq["version"] = "v03";
        LoadingClq(clq).Should().Throw<ConfigException>().WithMessage("*version must be one of 'v01', 'v02'*");

        var rlq = Rlq(); rlq["questionnaire"] = "gd";
        LoadingRlq(rlq).Should().Throw<ConfigException>().WithMessage("*questionnaire must be one of 'rlq', 'rlq-ed'*");
    }

    [Fact]
    public void UnknownRoleOrProperty_IsRejected()
    {
        var unknownRole = Clq();
        unknownRole["columns"]!["materialChange"] = new JsonObject { ["column"] = "Z", ["header"] = "" };
        LoadingClq(unknownRole).Should().Throw<ConfigException>();

        var unknownProperty = Rlq(); unknownProperty["deviationThreshold"] = 0.25;
        LoadingRlq(unknownProperty).Should().Throw<ConfigException>();
    }

    [Fact]
    public void RoleOfAnotherVersionOrVariant_IsRejected()
    {
        var stability = Clq("v01");
        stability["columns"]!["answerStability"] = new JsonObject { ["column"] = "K", ["header"] = "" };
        LoadingClq(stability).Should().Throw<ConfigException>().WithMessage("*columns.answerStability is not part of CLQ v01*");

        var how = Rlq("rlq", "v01");
        how["columns"]!["howExplanation"] = new JsonObject { ["column"] = "M", ["header"] = "" };
        LoadingRlq(how).Should().Throw<ConfigException>().WithMessage("*columns.howExplanation is not part of RLQ v01*");

        var holding = Rlq("rlq", "v02");
        holding["columns"]!["answerHolding"] = new JsonObject { ["column"] = "U", ["header"] = "" };
        LoadingRlq(holding).Should().Throw<ConfigException>().WithMessage("*columns.answerHolding is not part of RLQ v02*");
    }

    [Fact]
    public void MissingRole_DuplicateLetters_AndBadLetters_AreRejected()
    {
        var missing = Rlq("rlq-ed", "v01"); missing["columns"]!.AsObject().Remove("answerEboe");
        LoadingRlq(missing).Should().Throw<ConfigException>().WithMessage("*columns.answerEboe is required*");

        var duplicate = Clq(); duplicate["columns"]!["guidance"]!["column"] = "D";
        LoadingClq(duplicate).Should().Throw<ConfigException>().WithMessage("*Column letters must be distinct*");

        var bad = Clq(); bad["columns"]!["xrefId"]!["column"] = "N1";
        LoadingClq(bad).Should().Throw<ConfigException>().WithMessage("*columns.xrefId.column must be a valid column letter*");

        var noHeader = Clq(); noHeader["columns"]!["xrefId"]!.AsObject().Remove("header");
        LoadingClq(noHeader).Should().Throw<ConfigException>().WithMessage("*columns.xrefId.header is required*");
    }

    [Fact]
    public void BadRows_AreRejected_WithEveryError()
    {
        var json = Clq();
        json["sections"] = JsonNode.Parse("""
            [ { "headerRow": 5, "firstDataRow": 5, "lastDataRow": 9, "expectedName": "S1" },
              { "headerRow": 10, "firstDataRow": 12, "lastDataRow": 11, "expectedName": "S2" },
              { "headerRow": 1, "firstDataRow": 3, "lastDataRow": 3, "expectedName": " S3" } ]
            """);

        LoadingClq(json).Should().Throw<ConfigException>()
            .Where(e => e.Message.Contains("sections[0].firstDataRow (5) must be greater than headerRow (5)")
                     && e.Message.Contains("sections[1].lastDataRow (11) must not be less than firstDataRow (12)")
                     && e.Message.Contains("sections[2].headerRow (1) must be below headerRow (2)")
                     && e.Message.Contains("sections[2].expectedName ' S3' must not start or end with whitespace"));
    }

    [Fact]
    public void OverlappingRows_AreRejected()
    {
        var chapterInSection = Clq();
        chapterInSection["chapters"] = JsonNode.Parse("""[ { "row": 7, "expectedName": "C" } ]""");
        LoadingClq(chapterInSection).Should().Throw<ConfigException>().WithMessage("*uses row 7, which chapters[0] uses already*");

        var overlap = Rlq();
        overlap["sections"] = JsonNode.Parse("""
            [ { "headerRow": 3, "firstDataRow": 4, "lastDataRow": 21, "expectedName": "A" },
              { "headerRow": 20, "firstDataRow": 22, "lastDataRow": 30, "expectedName": "B" } ]
            """);
        LoadingRlq(overlap).Should().Throw<ConfigException>().WithMessage("*uses row 20*");
    }

    [Fact]
    public void ChaptersAreRequiredForClq_AndNotAllowedForRlq()
    {
        var clq = Clq(); clq.Remove("chapters");
        LoadingClq(clq).Should().Throw<ConfigException>().WithMessage("*chapters is required*");

        var rlq = Rlq(); rlq["chapters"] = new JsonArray();
        LoadingRlq(rlq).Should().Throw<ConfigException>();   // unknown property for RLQ
    }

    [Fact]
    public void NameCheck_ComparesWithCollapsedWhitespace_AndReportsEachMismatch()
    {
        IReadOnlyList<ExcelRowStructure> rows =
        [
            new(4, new Dictionary<string, ExcelCellStructure> { ["D"] = new("Chapter  A ", null, null, null) }),
            new(5, new Dictionary<string, ExcelCellStructure> { ["D"] = new("Section one", null, null, null) }),
        ];
        var expected = ClqStructureLoader.Load(Clq().ToJsonString()).NameExpectations();

        var mismatches = StructureNameCheck.Verify(rows, "d", expected);

        mismatches.Should().BeEquivalentTo(new[]
        {
            new StructureNameMismatch(5, "D5", "section", "Section 1", "Section one"),
            new StructureNameMismatch(10, "D10", "section", "Section 2", null),
        }, o => o.WithStrictOrdering());
    }
}
