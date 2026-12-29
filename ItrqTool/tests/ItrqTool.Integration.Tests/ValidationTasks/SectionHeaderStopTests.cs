using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.ClqV0xCrossVersion;
using ItrqTool.Integration.Tests.WorksheetStructure;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// A wrong or empty chapter or section header in any of the three workbooks ends the run (user decision
/// 2026-12-28): the report holds the header findings and is marked halted.
/// </summary>
public sealed class SectionHeaderStopTests
{
    private static void AssertStopped(ValidationReport report, string cell, string checkResultStart)
    {
        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle(Dump(report.Findings))
            .Which.Should().Match<ValidationFinding>(f =>
                f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Fatal
                && f.CellAddresses == cell && f.CheckResult.StartsWith(checkResultStart));
    }

    private static void ClearRow12(IXLWorksheet ws)
    {
        ws.Row(12).Clear(XLClearOptions.Contents);
        ws.Cell("H6").Clear(XLClearOptions.Contents); // would be a finding if the run went on
    }

    [Theory]
    [InlineData(V01, "current")]
    [InlineData(V01, "template")]
    [InlineData(V01, "previous")]
    [InlineData(V02, "current")]
    [InlineData(V02, "template")]
    [InlineData(V02, "previous")]
    [InlineData(V02PrevV01, "current")]
    [InlineData(V02PrevV01, "template")]
    [InlineData(V02PrevV01, "previous")]
    public async Task Rlq_EmptySectionHeaderRow_StopsTheRun(string version, string workbook)
    {
        var report = await Rlq(version,
            current:  workbook == "current"  ? ClearRow12 : null,
            template: workbook == "template" ? ClearRow12 : null,
            previous: workbook == "previous" ? ClearRow12 : null);

        var name = workbook switch
        {
            "current" => "the current response", "template" => "the empty template", _ => "the previous response",
        };
        AssertStopped(report, "D12", $"Section header in {name} at D12 is blank; expected '");
    }

    [Fact]
    public async Task Rlq_AnotherSectionName_StopsTheRun_ExtraSpacesDoNot()
    {
        AssertStopped(await Rlq(V01, current: ws => ws.Cell("D5").Value = "Another section"),
            "D5", "Section header in the current response at D5 is 'Another section'; expected 'Section One'.");

        (await Rlq(V01, current: ws => ws.Cell("D5").Value = "Section  One ")).Findings.Should().BeEmpty();
    }

    [Fact]
    public async Task Rlq_LoweredSeverity_StillStopsTheRun()
    {
        var report = await Rlq(V01, current: ClearRow12,
            parameters: p => p["severityOverrides"] = "structure.section-header-mismatch=Information");

        report.Halted.Should().BeTrue();
        report.Findings.Should().ContainSingle().Which.Evaluation.Should().Be(FindingEvaluation.Information);
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public Task Clq_EmptySectionHeaderRow_StopsTheRun_NoQuestionIsReportedAsAbsent(string version) =>
        ClqCrossVersionFixture.With(version, async t =>
        {
            ClqCrossVersionFixture.Edit(t.CurrentPath, ws => ws.Row(5).Clear(XLClearOptions.Contents));

            AssertStopped(await t.Run(), "D5", "Section header in the current response at D5 is blank; expected '");
        });

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public Task Clq_AnotherChapterNameLastYear_StopsTheRun(string version) =>
        ClqCrossVersionFixture.With(version, async t =>
        {
            var row = ClqTaskParameters.DeclaredHeaderNames(t.Previous).Keys.Min();
            ClqCrossVersionFixture.Edit(t.PreviousPath, ws => ws.Cell(row, "D").Value = "Another chapter");

            AssertStopped(await t.Run(), $"D{row}",
                $"Chapter header in the previous response at D{row} is 'Another chapter'; expected '");
        });

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task Gd_BlankRowAboveTheLastSectionHeader_StopsTheRun(string version)
    {
        AssertStopped(await Gd(version, current: ws => ws.Row(9).InsertRowsBelow(1)),
            "D10", "Section header in the current response at D10 is blank");
        AssertStopped(await Gd(version, previous: ws => ws.Row(9).InsertRowsBelow(1)),
            "D10", "Section header in the previous response at D10 is blank");
    }
}
