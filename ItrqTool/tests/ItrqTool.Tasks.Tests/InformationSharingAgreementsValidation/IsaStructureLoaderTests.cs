using FluentAssertions;
using ItrqTool.Tasks.InformationSharingAgreementsValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;
using static ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation.IsaTestData;

namespace ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation;

public sealed class IsaStructureLoaderTests
{
    private static string Errors(string json) =>
        FluentActions.Invoking(() => IsaStructureLoader.Load(json, "v01"))
            .Should().Throw<ConfigException>().Which.Message;

    [Fact]
    public void Load_ValidFile_MapsEverything()
    {
        var s = IsaStructureLoader.Load(StructureJson(), "v01");

        s.SchemaRef.Questionnaire.Should().Be("isa");
        s.SchemaRef.Version.Should().Be("v01");
        s.SheetName.Should().Be(Sheet);
        (s.Title!.Column, s.Title.Row, s.Title.Text).Should().Be(("B", 2, "Title"));
        (s.Table!.HeaderRow, s.Table.FirstRow, s.Table.LastRow).Should().Be((3, 4, 7));
        s.Table.Columns!.Roles().Select(r => (r.Role, r.Spec!.Column)).Should().Equal(
            ("name", "B"), ("validationDate", "C"), ("cessationDate", "D"), ("scope", "E"));
    }

    [Fact]
    public void ToWorksheetSchema_ListsTheTitleThenTheTableHeaders()
    {
        var schema = Structure().ToWorksheetSchema();

        schema.Questionnaire.Should().Be("isa");
        schema.SheetName.Should().Be(Sheet);
        schema.HeaderRow.Should().Be(3);
        schema.Columns.Select(c => (c.Column, c.Row, c.CanonicalHeader)).Should().Equal(
            ("B", 2, "Title"),
            ("B", null, "name header"), ("C", null, "validationDate header"),
            ("D", null, "cessationDate header"), ("E", null, "scope header"));
    }

    [Theory]
    [InlineData("gcl", "v01", "questionnaire must be 'isa' (found 'gcl').")]
    [InlineData("isa", "v02", "version must be 'v01' (found 'v02').")]
    public void Load_WrongIdentity_IsRejected(string questionnaire, string version, string expected) =>
        Errors(StructureJson(version: version, questionnaire: questionnaire)).Should().Contain(expected);

    [Fact]
    public void Load_MissingTableRole_IsRejected() =>
        Errors(StructureJson(columns: string.Join(",", Col("name", "B"), Col("validationDate", "C"), Col("scope", "E"))))
            .Should().Contain("table.columns.cessationDate is required.");

    [Fact]
    public void Load_UnknownTableRole_IsRejected() =>
        Errors(StructureJson(columns: TableColumns() + "," + Col("status", "F"))).Should().Contain("status");

    [Fact]
    public void Load_DuplicateLetters_AreRejected() =>
        Errors(StructureJson(columns: TableColumns(cessation: "C"))).Should().Contain("table.columns letters must be distinct.");

    [Fact]
    public void Load_BadLetter_IsRejected() =>
        Errors(StructureJson(columns: TableColumns(scope: "E1")))
            .Should().Contain("table.columns.scope.column must be a valid column letter");

    [Fact]
    public void Load_HeaderWithoutText_IsRejected() =>
        Errors(StructureJson(columns: TableColumns().Replace("\"header\":\"scope header\"", "\"header\":null")))
            .Should().Contain("table.columns.scope.header is required");

    [Theory]
    [InlineData(3, 3, 7, "table.firstRow (3) must be below table.headerRow (3).")]
    [InlineData(3, 6, 5, "table.lastRow (5) must not be above table.firstRow (6).")]
    [InlineData(3, 4, 0, "table.lastRow (0) must be a positive integer.")]
    [InlineData(2, 4, 7, "title.row (2) must be above table.headerRow (2).")]
    public void Load_BadTableRows_AreRejected(int header, int first, int last, string expected) =>
        Errors(StructureJson(headerRow: header, firstRow: first, lastRow: last)).Should().Contain(expected);

    [Fact]
    public void Load_TitleWithoutText_IsRejected() =>
        Errors(StructureJson(title: """{"column":"B","row":2}""")).Should().Contain("title.text is required");

    [Fact]
    public void Load_MissingTable_IsRejected() =>
        Errors("""{"questionnaire":"isa","version":"v01","formatVersion":1,"sheetName":"S","title":{"column":"B","row":2,"text":""}}""")
            .Should().Contain("table is required.");

    [Fact]
    public void Load_UnknownProperty_IsRejected() =>
        Errors(StructureJson().Replace("\"formatVersion\":1,", "\"formatVersion\":1,\"fields\":{},")).Should().Contain("fields");
}
