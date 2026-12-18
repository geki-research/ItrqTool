using FluentAssertions;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

public sealed class GclStructureLoaderTests
{
    private static string Errors(string json) =>
        FluentActions.Invoking(() => GclStructureLoader.Load(json, "v01"))
            .Should().Throw<ConfigException>().Which.Message;

    [Fact]
    public void Load_ValidFile_MapsEverything()
    {
        var s = GclStructureLoader.Load(StructureJson(), "v01");

        s.SchemaRef.Questionnaire.Should().Be("gcl");
        s.SchemaRef.Version.Should().Be("v01");
        s.SheetName.Should().Be(Sheet);
        s.Title!.Text.Should().Be("Title");
        s.Fields!.Roles().Select(r => (r.Role, r.Spec!.Row, r.Spec.Label)).Should().Equal(
            ("referenceYear", 3, "Reference year"), ("yearType", 4, "Year type"),
            ("referencePeriod", 5, "Reference period"), ("comments", 6, "Comments"));
        s.Totals!.Row.Should().Be(7);
        (s.Table!.HeaderRow, s.Table.FirstRow, s.Table.LastRow).Should().Be((9, 10, 13));
        s.Table.Columns!.Roles().Select(r => r.Spec!.Column).Should().Equal("B", "C", "D", "E", "F");
    }

    [Fact]
    public void ToWorksheetSchema_ListsTheTitleThenTheTableHeaders()
    {
        var schema = Structure().ToWorksheetSchema();

        schema.Questionnaire.Should().Be("gcl");
        schema.HeaderRow.Should().Be(9);
        schema.Columns.Select(c => (c.Column, c.Row, c.CanonicalHeader)).Should().Equal(
            ("B", 2, "Title"),
            ("B", null, "number header"), ("C", null, "submissionDate header"), ("D", null, "incidentReference header"),
            ("E", null, "grossCosts header"), ("F", null, "recoveries header"));
    }

    [Theory]
    [InlineData("rle", "v01", "questionnaire must be 'gcl' (found 'rle').")]
    [InlineData("gcl", "v02", "version must be 'v01' (found 'v02').")]
    public void Load_WrongIdentity_IsRejected(string questionnaire, string version, string expected) =>
        Errors(StructureJson(version: version, questionnaire: questionnaire)).Should().Contain(expected);

    [Fact]
    public void Load_MissingTableRole_IsRejected() =>
        Errors(StructureJson(columns: TableColumns().Replace(Col("recoveries", "F"), "").TrimEnd(',', ' ', '\n', '\r')))
            .Should().Contain("table.columns.recoveries is required.");

    [Fact]
    public void Load_UnknownTableRole_IsRejected() =>
        Errors(StructureJson(columns: TableColumns() + "," + Col("status", "G"))).Should().Contain("status");

    [Fact]
    public void Load_DuplicateLetters_AreRejected() =>
        Errors(StructureJson(columns: TableColumns(date: "D"))).Should().Contain("table.columns letters must be distinct.");

    [Fact]
    public void Load_BadLetter_IsRejected() =>
        Errors(StructureJson(columns: TableColumns(date: "C1")))
            .Should().Contain("table.columns.submissionDate.column must be a valid column letter");

    [Fact]
    public void Load_MissingField_IsRejected() =>
        Errors(StructureJson(fields: Fields(comments: "\"comments\":null"))).Should().Contain("fields.comments is required.");

    [Fact]
    public void Load_FieldWithPaddedLabel_IsRejected() =>
        Errors(StructureJson(fields: Fields(comments: "\"comments\":{\"row\":6,\"label\":\" Comments\"}")))
            .Should().Contain("fields.comments.label ' Comments' must not start or end with whitespace.");

    [Fact]
    public void Load_TwoPartsOnOneRow_AreRejected() =>
        Errors(StructureJson(fields: Fields(comments: "\"comments\":{\"row\":5,\"label\":\"Comments\"}")))
            .Should().Contain("fields.referencePeriod.row, fields.comments.row name the same row (5)");

    [Fact]
    public void Load_FieldBelowTheTableHeader_IsRejected() =>
        Errors(StructureJson(totals: """{"row":9,"labelColumn":"D","label":"Total"}"""))
            .Should().Contain("totals.row (9) must be above table.headerRow (9).");

    [Theory]
    [InlineData(9, 9, 13, "table.firstRow (9) must be below table.headerRow (9).")]
    [InlineData(9, 12, 11, "table.lastRow (11) must not be above table.firstRow (12).")]
    [InlineData(9, 10, 0, "table.lastRow (0) must be a positive integer.")]
    public void Load_BadTableRows_AreRejected(int header, int first, int last, string expected) =>
        Errors(StructureJson(headerRow: header, firstRow: first, lastRow: last)).Should().Contain(expected);

    [Fact]
    public void Load_TitleWithoutText_IsRejected() =>
        Errors(StructureJson(title: """{"column":"B","row":2}"""))
            .Should().Contain("title.text is required");

    [Fact]
    public void Load_UnknownProperty_IsRejected() =>
        Errors(StructureJson().Replace("\"formatVersion\":1,", "\"formatVersion\":1,\"extra\":1,")).Should().Contain("extra");
}
