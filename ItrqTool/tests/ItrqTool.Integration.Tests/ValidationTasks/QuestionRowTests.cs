using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.ClqV0xCrossVersion;
using ItrqTool.Integration.Tests.GdV01;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>Which rows are a question of their own (user decisions 2026-12-28).</summary>
public sealed class QuestionRowTests
{
    // RLQ: two different questions in adjacent rows carry one XrefId. The second one must not vanish as a
    // continuation row of the first.
    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    [InlineData(V02PrevV01)]
    public async Task Rlq_AdjacentQuestionsWithOneId_AreReportedAsDuplicated(string version)
    {
        Action<IXLWorksheet> sameId(string column) => ws => ws.Cell($"{column}7").Value = "x1";
        var current = sameId(version == V01 ? "Q" : "R");

        var inAll = await Rlq(version, ws => { current(ws); ws.Range("H7:L7").Clear(XLClearOptions.Contents); },
            current, sameId(version == V02 ? "R" : "Q"));
        var inTheResponse = await Rlq(version, current);

        foreach (var report in new[] { inAll, inTheResponse })
        {
            report.Halted.Should().BeTrue();
            report.Findings.Should().OnlyContain(f =>
                f.Evaluation == FindingEvaluation.Fatal && f.CheckResult.Contains("duplicated ('x1')"), Dump(report.Findings));
            report.Findings.Should().Contain(f => f.CellAddresses.EndsWith('7'));
        }
    }

    // CLQ: the unit emptied a question text; the answer is missing too. Both findings name the question.
    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public Task Clq_EmptiedQuestionText_IsAChangedText_AndTheAnswerIsChecked(string version) =>
        ClqCrossVersionFixture.With(version, async t =>
        {
            ClqCrossVersionFixture.Edit(t.CurrentPath, ws =>
            {
                ws.Cell("D6").Clear(XLClearOptions.Contents);
                ws.Cell("H6").Clear(XLClearOptions.Contents);
            });

            var findings = (await t.Run()).Findings;

            GdV01Assert.Exactly(findings,
                new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Warning, "D6", "question text"),
                new GdV01ExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Error, "H6", "is empty"));
            findings.Should().OnlyContain(f => f.QuestionNumber == "1.1" && !string.IsNullOrWhiteSpace(f.QuestionText));
        });

    // CLQ v02: the checks of the answer-stability column name the question, too.
    [Fact]
    public Task ClqV02_EmptiedQuestionText_TheStabilityFindingNamesTheQuestion() =>
        ClqCrossVersionFixture.With(V02, async t =>
        {
            ClqCrossVersionFixture.Edit(t.CurrentPath, ws =>
            {
                ws.Cell("D6").Clear(XLClearOptions.Contents);
                ws.Cell("K6").Clear(XLClearOptions.Contents);
            });

            var findings = (await t.Run()).Findings;

            GdV01Assert.Exactly(findings,
                new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Warning, "D6", "question text"),
                new GdV01ExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Error, "K6", "is empty"));
            findings.Should().OnlyContain(f => f.QuestionNumber == "1.1" && !string.IsNullOrWhiteSpace(f.QuestionText));
        });

    // CLQ: last year's text cell is empty, its id and answer are there. The years are matched by id.
    [Theory]
    [InlineData(V01)]
    [InlineData(V02)]
    public Task Clq_EmptyQuestionTextLastYear_IsStillMatchedById(string version) =>
        ClqCrossVersionFixture.With(version, async t =>
        {
            t.SetPreviousAnswer("4", 6);
            ClqCrossVersionFixture.Edit(t.PreviousPath, ws => ws.Cell("D6").Clear(XLClearOptions.Contents));

            GdV01Assert.Exactly((await t.Run()).Findings,
                new GdV01ExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "H6", "4 → 2"));
        });
}
