using System.Text.Json.Nodes;
using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralData;

public sealed class GdStructureLoaderTests
{
    private static readonly string[] V02Roles =
    [
        "questionNumber:C", "text:D", "guidance:E", "requestedType:F", "previousAnswer:G", "answer:H",
        "requestedExplanation:I", "previousExplanation:J", "currentExplanation:K", "materialChange:L",
        "howExplanation:M", "providedBy:P", "xrefId:R",
    ];

    // A valid synthetic GD structure; v01 drops howExplanation and keys provided-by/xref at O/Q.
    private static JsonObject Valid(string version)
    {
        var columns = new JsonObject();
        foreach (var entry in V02Roles)
        {
            var (role, letter) = (entry.Split(':')[0], entry.Split(':')[1]);
            if (version == "v01")
            {
                if (role == "howExplanation") continue;
                letter = role switch { "providedBy" => "O", "xrefId" => "Q", _ => letter };
            }
            columns[role] = new JsonObject { ["column"] = letter, ["header"] = $"{role} header" };
        }
        return new JsonObject
        {
            ["questionnaire"] = "gd",
            ["version"] = version,
            ["formatVersion"] = 1,
            ["sheetName"] = "General Data",
            ["headerRow"] = 2,
            ["columns"] = columns,
            ["sections"] = JsonNode.Parse("""
                [ { "headerRow": 3, "firstDataRow": 4, "lastDataRow": 9, "expectedName": "G-CO", "materialChangeRequired": false },
                  { "headerRow": 10, "firstDataRow": 11, "lastDataRow": 43, "expectedName": "G-ST", "materialChangeRequired": true } ]
                """),
        };
    }

    private static Action Loading(JsonObject json, string version) =>
        () => GdStructureLoader.Load(json.ToJsonString(), version);

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void ValidStructure_Loads(string version)
    {
        var structure = GdStructureLoader.Load(Valid(version).ToJsonString(), version);

        structure.SchemaRef.Questionnaire.Should().Be("gd");
        structure.SchemaRef.Version.Should().Be(version);
        structure.Sections.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("questionnaire-rlq",   "questionnaire must be 'gd' (found 'rlq').")]
    [InlineData("questionnaire-GD",    "questionnaire must be 'gd' (found 'GD').")]
    [InlineData("version-v01",         "version must be 'v02' (found 'v01').")]
    [InlineData("version-missing",     "version must be 'v02' (found nothing).")]
    [InlineData("formatVersion-2",     "formatVersion 2 is not supported (expected 1).")]
    [InlineData("formatVersion-missing", "formatVersion is required.")]
    [InlineData("headerRow-missing",   "headerRow is required.")]
    [InlineData("headerRow-0",         "headerRow (0) must be a positive integer.")]
    [InlineData("columns-missing",     "columns is required.")]
    [InlineData("xrefId-missing",      "columns.xrefId is required.")]
    [InlineData("howExplanation-missing", "columns.howExplanation is required.")]
    [InlineData("xrefId-blank",        "columns.xrefId.column must not be empty.")]
    [InlineData("xrefId-digit",        "columns.xrefId.column must be a valid column letter (e.g. 'A', 'AA').")]
    [InlineData("answer-header-missing", "columns.answer.header is required (use \"\" for a blank header cell).")]
    [InlineData("answer-duplicate-letter", "Column letters must be distinct.")]
    [InlineData("sections-missing",    "sections is required.")]
    [InlineData("sections-empty",      "Sections must not be empty.")]
    [InlineData("section-bad-range",   "Section (header row 3): firstDataRow (3) must be greater than headerRow (3).")]
    [InlineData("sheetName-blank",     "SheetName must not be empty.")]
    public void InvalidV02Structure_IsRejectedWithItsReason(string mutation, string expected)
    {
        var json = Valid("v02");
        var columns = json["columns"]!.AsObject();
        switch (mutation)
        {
            case "questionnaire-rlq":       json["questionnaire"] = "rlq"; break;
            case "questionnaire-GD":        json["questionnaire"] = "GD"; break;
            case "version-v01":             json["version"] = "v01"; break;
            case "version-missing":         json.Remove("version"); break;
            case "formatVersion-2":         json["formatVersion"] = 2; break;
            case "formatVersion-missing":   json.Remove("formatVersion"); break;
            case "headerRow-missing":       json.Remove("headerRow"); break;
            case "headerRow-0":             json["headerRow"] = 0; break;
            case "columns-missing":         json.Remove("columns"); break;
            case "xrefId-missing":          columns.Remove("xrefId"); break;
            case "howExplanation-missing":  columns.Remove("howExplanation"); break;
            case "xrefId-blank":            columns["xrefId"]!["column"] = " "; break;
            case "xrefId-digit":            columns["xrefId"]!["column"] = "R1"; break;
            case "answer-header-missing":   columns["answer"]!.AsObject().Remove("header"); break;
            case "answer-duplicate-letter": columns["answer"]!["column"] = "c"; break;
            case "sections-missing":        json.Remove("sections"); break;
            case "sections-empty":          json["sections"] = new JsonArray(); break;
            case "section-bad-range":       json["sections"]![0]!["firstDataRow"] = 3; break;
            case "sheetName-blank":         json["sheetName"] = ""; break;
            default: throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        Loading(json, "v02").Should().Throw<ConfigException>().Which.Message.Should().Contain(expected);
    }

    [Fact]
    public void V01Structure_DeclaringHowExplanation_IsRejected()
    {
        var json = Valid("v01");
        json["columns"]!["howExplanation"] = new JsonObject { ["column"] = "M", ["header"] = "M" };

        Loading(json, "v01").Should().Throw<ConfigException>()
            .Which.Message.Should().Contain("columns.howExplanation is not part of GD v01.");
    }

    [Theory]
    [InlineData("unknown-role")]
    [InlineData("unknown-top-level")]
    [InlineData("unknown-column-property")]
    public void UnknownProperty_IsRejectedByStrictLoading(string where)
    {
        var json = Valid("v02");
        switch (where)
        {
            case "unknown-role":            json["columns"]!["xref"] = new JsonObject { ["column"] = "S", ["header"] = "" }; break;
            case "unknown-top-level":       json["deviationThreshold"] = 0.25; break;
            case "unknown-column-property": json["columns"]!["answer"]!["row"] = 3; break;
        }

        Loading(json, "v02").Should().Throw<ConfigException>()
            .Which.Message.Should().StartWith("Configuration could not be parsed:");
    }

    [Fact]
    public void SeveralProblems_AreAllReportedTogether()
    {
        var json = Valid("v02");
        json["questionnaire"] = "rlq";
        json.Remove("headerRow");
        json["columns"]!.AsObject().Remove("answer");

        Loading(json, "v02").Should().Throw<ConfigException>().Which.Message.Should()
            .Contain("questionnaire must be 'gd'").And.Contain("headerRow is required.").And.Contain("columns.answer is required.");
    }

    [Fact]
    public void ToV02Config_MapsEveryRoleSectionAndSetting()
    {
        var overrides = new Dictionary<string, FindingEvaluation> { ["cross-year.answer-deviation"] = FindingEvaluation.Information };
        var config = GdStructureLoader.Load(Valid("v02").ToJsonString(), "v02").ToV02Config(0.3, ["Yes", "Partly"], overrides);

        config.Validate().Should().BeEmpty();
        config.ValidateForValidation().Should().BeEmpty();
        new[]
        {
            config.QuestionNumberColumn, config.TextColumn, config.GuidanceColumn, config.RequestedTypeColumn,
            config.PreviousAnswerColumn, config.AnswerColumn, config.RequestedExplanationColumn,
            config.PreviousExplanationColumn, config.CurrentExplanationColumn, config.MaterialChangeColumn,
            config.HowExplanationColumn, config.ProvidedByColumn, config.XrefIdColumn,
        }.Should().Equal("C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "P", "R");
        config.SheetName.Should().Be("General Data");
        config.Sections.Select(s => s.ExpectedName).Should().Equal("G-CO", "G-ST");
        config.Sections[1].MaterialChangeRequired.Should().BeTrue();
        config.DeviationThreshold.Should().Be(0.3);
        config.MaterialChangeExplanationTriggers.Should().Equal("Yes", "Partly");
        config.SeverityOverrides.Should().BeSameAs(overrides);
    }

    [Fact]
    public void ToV01Config_MapsEveryRole()
    {
        var config = GdStructureLoader.Load(Valid("v01").ToJsonString(), "v01")
            .ToV01Config(0.25, new Dictionary<string, FindingEvaluation>());

        config.Validate().Should().BeEmpty();
        new[]
        {
            config.QuestionNumberColumn, config.TextColumn, config.GuidanceColumn, config.RequestedTypeColumn,
            config.PreviousAnswerColumn, config.AnswerColumn, config.RequestedExplanationColumn,
            config.PreviousExplanationColumn, config.CurrentExplanationColumn, config.MaterialChangeColumn,
            config.ProvidedByColumn, config.XrefIdColumn,
        }.Should().Equal("C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "O", "Q");
        config.DeviationThreshold.Should().Be(0.25);
    }

    [Fact]
    public void ToWorksheetSchema_OrdersColumnsByIndex_LeavesRowNull_AndPassesVariantsThrough()
    {
        var json = Valid("v02");
        json["columns"]!["providedBy"]!["column"] = "Z";
        json["columns"]!["xrefId"]!["column"] = "AA";
        json["columns"]!["questionNumber"]!["column"] = "B";
        json["columns"]!["answer"]!["acceptedVariants"] = new JsonArray("Answers", "Antworten");

        var schema = GdStructureLoader.Load(json.ToJsonString(), "v02").ToWorksheetSchema();

        schema.SchemaFormatVersion.Should().Be(1);
        schema.Questionnaire.Should().Be("gd");
        schema.QuestionnaireVersion.Should().Be("v02");
        schema.SheetName.Should().Be("General Data");
        schema.HeaderRow.Should().Be(2);
        schema.Columns.Select(c => c.Column)
            .Should().Equal("B", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "Z", "AA");
        schema.Columns.Should().OnlyContain(c => c.Row == null);
        schema.Columns.Single(c => c.Column == "H").AcceptedVariants.Should().Equal("Answers", "Antworten");
        schema.Columns.Single(c => c.Column == "D").AcceptedVariants.Should().BeNull();
        schema.Columns.Single(c => c.Column == "AA").CanonicalHeader.Should().Be("xrefId header");
    }
}
