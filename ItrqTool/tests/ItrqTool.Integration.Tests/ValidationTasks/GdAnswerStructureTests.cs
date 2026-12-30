using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// GD: answers missing from or added to a question (user decision 2026-12-28). The section ends with its last
/// answer (row 12), as in a production structure file.
/// </summary>
public sealed class GdAnswerStructureTests
{
    private const int LastRow = 12;

    private static string Xref(string version) => version == V01 ? "Q" : "R";

    private static GdV01ExpectedFinding Removed(string version, string id, int row) =>
        new(ValidationCheck.Structure, FindingEvaluation.Error, $"{Xref(version)}{row}",
            $"Template answer (identity key '{id}', template row {row}) is absent from the response.");

    private static GdV01ExpectedFinding Added(string version, string id, int row) =>
        new(ValidationCheck.Structure, FindingEvaluation.Error, $"{Xref(version)}{row}",
            $"Response answer (identity key '{id}', row {row}) is absent from the empty template.");

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task UneditedTrio_NoFinding(string version) =>
        (await Gd(version, lastRow: LastRow)).Findings.Should().BeEmpty();

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task RowInserted_PushesTheLastAnswerOutOfItsSection_IsReportedAsRemoved(string version)
    {
        // Between header and first question, with an answer that would not even be a number.
        var report = await Gd(version, lastRow: LastRow,
            current: ws => { ws.Cell("H12").Value = "abc"; ws.Row(10).InsertRowsBelow(1); });

        report.Findings.Should().Contain(f => f.Evaluation == FindingEvaluation.Error
            && f.CheckResult == Removed(version, "Q2:A-02", 12).CheckResultSubstring, Dump(report.Findings));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task RowCleared_IsReportedAsRemoved(string version)
    {
        var report = await Gd(version, lastRow: LastRow, current: ws => ws.Row(12).Clear(XLClearOptions.Contents));

        GdV01Assert.Exactly(report.Findings, Removed(version, "Q2:A-02", 12));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task AnswerIdChanged_IsReportedAsRemovedAndAdded(string version)
    {
        var report = await Gd(version, lastRow: LastRow, current: ws => ws.Cell($"{Xref(version)}12").Value = "Q2:A-20");

        GdV01Assert.Exactly(report.Findings, Removed(version, "Q2:A-02", 12), Added(version, "Q2:A-20", 12));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public async Task QuestionMissing_IsReportedAsAMissingQuestionOnly(string version)
    {
        var report = await Gd(version, lastRow: LastRow, current: ws => ws.Row(4).Clear(XLClearOptions.Contents));

        report.Findings.Should().ContainSingle(Dump(report.Findings))
            .Which.CheckResult.Should().StartWith("Template question (identity key 'Q1'");
    }

    // Last year's cell holds the text "2,5", this year's the number 2.5: no change, and never 25.
    [Theory]
    [InlineData(V01)]
    [InlineData(V02PrevV01)]
    public async Task ADecimalCommaInAText_IsNotReadAsThousands(string version)
    {
        static void DecimalRule(IXLWorksheet ws) => ws.Cell("H12").CreateDataValidation().Decimal.EqualOrGreaterThan(0);

        var report = await Gd(version,
            current:  ws => { DecimalRule(ws); ws.Cell("H12").Value = 2.5; },
            template: DecimalRule,
            previous: ws => ws.Cell("H12").Value = "2,5");

        report.Findings.Should().NotContain(f => f.Check == ValidationCheck.Deviation, Dump(report.Findings));
    }
}
