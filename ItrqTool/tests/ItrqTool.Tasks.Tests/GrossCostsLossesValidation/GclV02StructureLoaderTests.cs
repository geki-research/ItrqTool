using FluentAssertions;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;
using V02 = ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclV02TestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

// The v02 shape of the GCL structure file: the split incident reference, the entity codes and the totals
// cells named by address; v01 and v02 each reject the other version's parts.
public sealed class GclV02StructureLoaderTests
{
    private static string Errors(string json, string version = "v02") =>
        FluentActions.Invoking(() => GclStructureLoader.Load(json, version))
            .Should().Throw<ConfigException>().Which.Message;

    private static string Totals(string cells) => $$"""{"row":7,"labelColumn":"D","label":"Total",{{cells}}}""";

    [Fact]
    public void Load_ValidV02File_MapsTheRolesAndTheTotalsCells()
    {
        var s = V02.Structure();

        s.IsV02.Should().BeTrue();
        s.TableRoles().Select(r => (r.Role, r.Spec!.Column)).Should().Equal(
            ("number", "B"), ("submissionDate", "C"), ("feIncidentReference", "D"), ("caIncidentReference", "E"),
            ("grossCosts", "F"), ("recoveries", "G"), ("submittingEntityCode", "H"), ("affectedEntityLei", "I"));
        s.DataColumns().Should().Equal("C", "D", "E", "F", "G", "H", "I");
        s.TotalsGrossCell().Should().Be(("E", 7));
        s.TotalsRecoveriesCell().Should().Be(("F", 7));
    }

    [Fact]
    public void V01File_TotalsSitInTheAmountColumnsOnTheTotalsRow()
    {
        var s = GclTestData.Structure();

        s.IsV02.Should().BeFalse();
        s.DataColumns().Should().Equal("C", "D", "E", "F");
        s.TotalsGrossCell().Should().Be(("E", 7));
        s.TotalsRecoveriesCell().Should().Be(("F", 7));
    }

    [Fact]
    public void ToWorksheetSchema_ListsTheTitleThenTheEightTableHeaders() =>
        V02.Structure().ToWorksheetSchema().Columns.Select(c => (c.Column, c.Row)).Should().Equal(
            ("B", 2), ("B", null), ("C", null), ("D", null), ("E", null), ("F", null), ("G", null), ("H", null), ("I", null));

    [Fact]
    public void Load_TotalsCellsInLowerCase_AreAccepted() =>
        GclStructureLoader.Load(V02.StructureJson(totals: Totals("\"grossCostsCell\":\"e7\",\"recoveriesCell\":\"f7\"")), "v02")
            .TotalsGrossCell().Should().Be(("E", 7));

    [Fact]
    public void Load_TotalsElsewhere_AreAccepted() =>
        GclStructureLoader.Load(V02.StructureJson(totals: Totals("\"grossCostsCell\":\"F8\",\"recoveriesCell\":\"G8\"")), "v02")
            .TotalsRecoveriesCell().Should().Be(("G", 8));

    [Fact]
    public void Load_V02WithoutItsRoles_IsRejected()
    {
        var errors = Errors(V02.StructureJson(columns: GclTestData.TableColumns()));

        errors.Should().Contain("table.columns.incidentReference is not part of GCL v02.")
            .And.Contain("table.columns.feIncidentReference is required.")
            .And.Contain("table.columns.caIncidentReference is required.")
            .And.Contain("table.columns.submittingEntityCode is required.")
            .And.Contain("table.columns.affectedEntityLei is required.");
    }

    [Fact]
    public void Load_V01WithV02Parts_IsRejected()
    {
        var errors = Errors(V02.StructureJson(version: "v01"), version: "v01");

        errors.Should().Contain("totals.grossCostsCell is not part of GCL v01.")
            .And.Contain("totals.recoveriesCell is not part of GCL v01.")
            .And.Contain("table.columns.feIncidentReference is not part of GCL v01.")
            .And.Contain("table.columns.affectedEntityLei is not part of GCL v01.")
            .And.Contain("table.columns.incidentReference is required.");
    }

    [Fact]
    public void Load_V02WithoutTotalsCells_IsRejected() =>
        Errors(V02.StructureJson(totals: """{"row":7,"labelColumn":"D","label":"Total"}"""))
            .Should().Contain("totals.grossCostsCell is required.").And.Contain("totals.recoveriesCell is required.");

    [Theory]
    [InlineData("E", "totals.grossCostsCell 'E' must be a single cell address (e.g. 'E7').")]
    [InlineData("E7:E8", "totals.grossCostsCell 'E7:E8' must be a single cell address (e.g. 'E7').")]
    [InlineData("E0", "totals.grossCostsCell 'E0' must be a single cell address (e.g. 'E7').")]
    [InlineData("$E$7", "totals.grossCostsCell '$E$7' must be a single cell address (e.g. 'E7').")]
    public void Load_MalformedTotalsCell_IsRejected(string address, string expected) =>
        Errors(V02.StructureJson(totals: Totals($"\"grossCostsCell\":\"{address}\",\"recoveriesCell\":\"F7\"")))
            .Should().Contain(expected);

    [Fact]
    public void Load_TotalsCellsInOneColumn_AreRejected() =>
        Errors(V02.StructureJson(totals: Totals("\"grossCostsCell\":\"E7\",\"recoveriesCell\":\"E8\"")))
            .Should().Contain("totals.grossCostsCell and totals.recoveriesCell must be in different columns.");

    [Theory]
    [InlineData("D7", "totals.grossCostsCell (D7) is the cell of the totals label.")]
    [InlineData("C4", "totals.grossCostsCell (C4) is the cell of the fields.yearType value.")]
    [InlineData("B6", "totals.grossCostsCell (B6) is the cell of the fields.comments label.")]
    [InlineData("B2", "totals.grossCostsCell (B2) is the cell of the title.")]
    [InlineData("E9", "totals.grossCostsCell (E9) must be above table.headerRow (9).")]
    [InlineData("E12", "totals.grossCostsCell (E12) must be above table.headerRow (9).")]
    public void Load_TotalsCellOnAnotherPart_IsRejected(string address, string expected) =>
        Errors(V02.StructureJson(totals: Totals($"\"grossCostsCell\":\"{address}\",\"recoveriesCell\":\"F7\"")))
            .Should().Contain(expected);

    [Fact]
    public void Load_V02DuplicateLetters_AreRejected() =>
        Errors(V02.StructureJson(columns: V02.TableColumns(feRef: "E")))
            .Should().Contain("table.columns letters must be distinct.");
}
