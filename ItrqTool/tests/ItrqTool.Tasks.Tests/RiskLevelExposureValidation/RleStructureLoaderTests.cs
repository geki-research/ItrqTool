using FluentAssertions;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.RiskLevelExposureValidation;
using Xunit;
using static ItrqTool.Tasks.Tests.RiskLevelExposureValidation.RleTestData;

namespace ItrqTool.Tasks.Tests.RiskLevelExposureValidation;

public sealed class RleStructureLoaderTests
{
    private static string Errors(string json) =>
        FluentActions.Invoking(() => RleStructureLoader.Load(json, "v01"))
            .Should().Throw<ConfigException>().Which.Message;

    [Fact]
    public void Load_ValidFile_MapsEverything()
    {
        var s = RleStructureLoader.Load(StructureJson(), "v01");

        s.SchemaRef.Questionnaire.Should().Be("rle");
        s.SchemaRef.Version.Should().Be("v01");
        s.SheetName.Should().Be("IT Risk Level Assessment");
        s.Columns!.Answer!.Column.Should().Be("G");
        s.DomainList.Select(d => (d.Row, d.Name, d.AnswerRow))
            .Should().Equal((3, "IT security risk", 4), (5, "IT change risk", 6));
    }

    [Fact]
    public void ToWorksheetSchema_ListsEveryRoleByColumnOrder()
    {
        var schema = Structure().ToWorksheetSchema();

        schema.Questionnaire.Should().Be("rle");
        schema.QuestionnaireVersion.Should().Be("v01");
        schema.HeaderRow.Should().Be(2);
        schema.Columns.Select(c => c.Column).Should().Equal("D", "E", "F", "G", "H", "K");
        schema.Columns[3].CanonicalHeader.Should().Be("answer header");
    }

    [Theory]
    [InlineData("gd", "v01", "questionnaire must be 'rle' (found 'gd').")]
    [InlineData("rle", "v02", "version must be 'v01' (found 'v02').")]
    public void Load_WrongIdentity_IsRejected(string questionnaire, string version, string expected) =>
        Errors(StructureJson(version: version, questionnaire: questionnaire)).Should().Contain(expected);

    [Fact]
    public void Load_MissingRole_IsRejected() =>
        Errors(StructureJson(columns: Columns().Replace(Col("explanation", "H") + ",", "")))
            .Should().Contain("columns.explanation is required.");

    [Fact]
    public void Load_UnknownRole_IsRejected() =>
        Errors(StructureJson(columns: Columns() + "," + Col("status", "J"))).Should().Contain("status");

    [Fact]
    public void Load_DuplicateLetters_AreRejected() =>
        Errors(StructureJson(columns: Columns(answer: "H"))).Should().Contain("Column letters must be distinct.");

    [Fact]
    public void Load_BadLetter_IsRejected() =>
        Errors(StructureJson(columns: Columns(answer: "G1")))
            .Should().Contain("columns.answer.column must be a valid column letter");

    [Fact]
    public void Load_NoDomains_IsRejected() =>
        Errors(StructureJson(domains: "")).Should().Contain("domains must list at least one domain.");

    [Theory]
    [InlineData("""{"row":3,"name":" "}""", "domains[0].name must not be empty.")]
    [InlineData("""{"row":3,"name":" A"}""", "domains[0].name ' A' must not start or end with whitespace.")]
    [InlineData("""{"row":3,"name":"A"},{"row":5,"name":"A"}""", "domains[1].name 'A' is listed more than once.")]
    [InlineData("""{"name":"A"}""", "domains[0].row is required.")]
    [InlineData("""{"row":2,"name":"A"}""", "domains[0].row (2) must be below headerRow (2).")]
    [InlineData("""{"row":3,"name":"A"},{"row":4,"name":"B"}""", "domains[1].row (4) overlaps another domain's rows")]
    public void Load_BadDomain_IsRejected(string domains, string expected) =>
        Errors(StructureJson(domains: domains)).Should().Contain(expected);

    [Fact]
    public void Load_UnknownProperty_IsRejected() =>
        Errors(StructureJson().Replace("\"headerRow\":2,", "\"headerRow\":2,\"extra\":1,")).Should().Contain("extra");
}
