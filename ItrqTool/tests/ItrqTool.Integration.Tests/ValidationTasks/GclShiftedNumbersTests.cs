using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// The incident numbers (B10:B1090) that a deleted, inserted or sorted table row changes are one finding per block of
/// neighbouring rows, not one per row (user decision 2026-12-29).
/// </summary>
public sealed class GclShiftedNumbersTests
{
    private static async Task<List<ValidationFinding>> Numbers(string version, Action<IXLWorksheet> edit)
    {
        var report = version == V01 ? await Gcl01(edit) : await Gcl02(edit);
        return report.Findings.Where(f => f.Check == ValidationCheck.FrozenValue).ToList();
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task ADeletedRow_IsOneError(string version)
    {
        var f = (await Numbers(version, ws => ws.Row(20).Delete())).Should().ContainSingle().Subject;

        f.CellAddresses.Should().Be("B20:B1090");
        f.Evaluation.Should().Be(FindingEvaluation.Error);
        f.QuestionNumber.Should().Be("11–1081");
        f.CheckResult.Should().Be(
            "The incident numbers in B20:B1090 (1071 rows) differ from the template. B20:B1089: each number is 1 higher; " +
            "B1090: empty. A table row was probably deleted.");
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task AnInsertedRow_IsOneError(string version)
    {
        var f = (await Numbers(version, ws => ws.Row(20).InsertRowsAbove(1))).Should().ContainSingle().Subject;

        f.CellAddresses.Should().Be("B20:B1090");
        f.CheckResult.Should().Contain("B20: empty; B21:B1090: each number is 1 lower. A table row was probably inserted.");
    }

    [Fact]
    public async Task RowsDeletedInTwoPlaces_ShowBothShifts()
    {
        var f = (await Numbers(V02, ws => { ws.Row(40).Delete(); ws.Row(20).Delete(); })).Should().ContainSingle().Subject;

        f.CheckResult.Should().Contain("B20:B38: each number is 1 higher; B39:B1088: each number is 2 higher; B1089:B1090: empty. " +
                                       "Table rows were probably deleted.");
    }

    [Fact]
    public async Task ADeletedAndAnInsertedRow_ShowBoth_AndTheRowsBelowAreNotReported()
    {
        var f = (await Numbers(V02, ws => { ws.Row(20).Delete(); ws.Row(40).InsertRowsAbove(1); })).Should().ContainSingle().Subject;

        f.CellAddresses.Should().Be("B20:B40");
        f.CheckResult.Should().Contain("B20:B39: each number is 1 higher; B40: empty. A table row was probably deleted.");
    }

    [Fact]
    public async Task NumbersInAnotherOrder_ListTheFirstTen()
    {
        var f = (await Numbers(V02, ws => { for (var r = 0; r < 30; r++) ws.Cell(100 + r, "B").Value = 120 - r; }))
            .Should().ContainSingle().Subject;

        f.CellAddresses.Should().Be("B100:B129");
        f.CheckResult.Should().Contain("B100: 120 instead of 91; B101: 119 instead of 92;").And.EndWith("and 20 more.")
            .And.NotContain("probably");
    }

    [Fact]
    public async Task AnEmptiedColumn_IsOneError()
    {
        var f = (await Numbers(V02, ws => ws.Range("B10:B1090").Clear(XLClearOptions.Contents))).Should().ContainSingle().Subject;

        f.CheckResult.Should().Be("The incident numbers in B10:B1090 (1081 rows) differ from the template. B10:B1090: empty.");
    }

    [Fact]
    public async Task SeparateRows_StaySeparate_WithTheMessageForOneNumber()
    {
        var found = await Numbers(V02, ws => { ws.Cell("B20").Value = 5; ws.Cell("B30").Clear(XLClearOptions.Contents); });

        found.Select(f => (f.CellAddresses, f.QuestionNumber, f.CheckResult)).Should().Equal(
            ("B20", "11", "Incident number at B20 differs from the template. Expected (template): 11. Actual (response): 5."),
            ("B30", "21", "Incident number at B30 differs from the template. Expected (template): 21. Actual (response): (empty)."));
    }
}
