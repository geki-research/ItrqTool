using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using ItrqTool.Domain.Validation;
using ItrqTool.Integration.Tests.GdV01;
using static ItrqTool.Integration.Tests.ClqV0xCrossVersion.ClqCrossVersionFixture;

namespace ItrqTool.Integration.Tests.ClqV0xCrossVersion;

/// <summary>
/// Exact-set proofs for <c>ControlLevelQuestionValidation_v02_prev_v01</c> and <c>_v01_prev_v02</c> through the real
/// task, reader and structure gate over <see cref="ClqCrossVersionFixture"/>. The theory argument is the CURRENT
/// version. Rows 6–9 are the first questions (Q001–Q004) of the first section.
/// </summary>
public sealed class ClqCrossVersionPerturbationTests
{
    private static GdV01ExpectedFinding Deviation(int row) =>
        new(ValidationCheck.Deviation, FindingEvaluation.Information, $"H{row}", "4 → 2");

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task CleanTrio_NoFindings(string version) => With(version, async t =>
    {
        var report = await t.Run();

        report.TaskType.Should().Be($"ControlLevelQuestionValidation_{version}_prev_{t.Previous}");
        report.Findings.Should().BeEmpty();
    });

    // Non-vacuity of the clean trio: every one of the 193 questions is read in both years and matched.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task EveryPreviousAnswerChanged_EveryQuestionDeviates(string version) => With(version, async t =>
    {
        var rows = t.QuestionRows();
        rows.Should().HaveCount(193);
        t.SetPreviousAnswer("4", [.. rows]);

        GdV01Assert.Exactly((await t.Run()).Findings, rows.Select(Deviation).ToArray());
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task InjectedPreviousAnswerDiffersFromLastYearsResponse_IsReportedAtF(string version) => With(version, async t =>
    {
        Edit(t.CurrentPath, ws => { ws.Cell(6, "F").Value = "3"; ws.Cell(7, "F").Value = Blank.Value; });

        GdV01Assert.Exactly((await t.Run()).Findings,
            new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Information, "F6", "('3')"),
            new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Information, "F7", "('')"));
    });

    // Switched off, an empty and a different F are not reported; the deviation check does not read F and still runs.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task LastYearsAnswerCheckSwitchedOff_OnlyTheDeviationIsReported(string version) => With(version, async t =>
    {
        t.SetPreviousAnswer("4", 6);
        Edit(t.CurrentPath, ws => { ws.Cell(6, "F").Value = Blank.Value; ws.Cell(7, "F").Value = "3"; });

        GdV01Assert.Exactly((await t.Run(checkLastYearsAnswerColumn: false)).Findings, Deviation(6));
    });

    // Two questions swapped their wording since last year. The same-version tasks report two id conflicts and skip
    // the deviation; by XrefId, Q001 is compared with last year's Q001.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task WordingSwappedBetweenTwoIds_ComparedByXrefId(string version) => With(version, async t =>
    {
        foreach (var path in new[] { t.CurrentPath, t.TemplatePath })
            Edit(path, ws =>
            {
                var first = ws.Cell(6, "D").GetString();
                ws.Cell(6, "D").Value = ws.Cell(7, "D").GetString();
                ws.Cell(7, "D").Value = first;
            });
        t.SetPreviousAnswer("4", 6);

        GdV01Assert.Exactly((await t.Run()).Findings, Deviation(6));
    });

    // The unit reworded a question itself: reported against the template, and still compared with last year.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task WordingChangedInTheResponseOnly_AlteredTextAndDeviation(string version) => With(version, async t =>
    {
        Edit(t.CurrentPath, ws => ws.Cell(6, "D").Value = "1.1) zzz");
        t.SetPreviousAnswer("4", 6);

        GdV01Assert.Exactly((await t.Run()).Findings,
            new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Warning, "D6", "question text"),
            Deviation(6));
    });

    // A new id with last year's wording: no lookalike warning, just no baseline.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task XrefIdNewThisYear_HasNoBaseline(string version) => With(version, async t =>
    {
        foreach (var path in new[] { t.CurrentPath, t.TemplatePath })
            Edit(path, ws => ws.Cell(6, t.Xref).Value = "NEW-1");

        GdV01Assert.Exactly((await t.Run()).Findings, new GdV01ExpectedFinding(
            ValidationCheck.Structure, FindingEvaluation.Information, $"{t.Xref}6",
            "No previous-year question has the identity key 'NEW-1'"));
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task BlankXrefIdInPrevious_FatalAtThePreviousVersionsColumn(string version) => With(version, async t =>
    {
        Edit(t.PreviousPath, ws => ws.Cell(6, t.PreviousXref).Value = Blank.Value);

        var report = await t.Run();

        report.Halted.Should().BeNull();
        GdV01Assert.Exactly(report.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal, $"{t.PreviousXref}6", "the previous response"),
            new GdV01ExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Information, $"{t.Xref}6", "'Q001'"));
    });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task PreviousWorkbookOfTheCurrentVersion_IsReportedAsUnexpectedStructure(string version) => With(version, async t =>
    {
        t.WritePreviousInTheCurrentVersion();

        var findings = (await t.Run()).Findings;

        findings[0].Evaluation.Should().Be(FindingEvaluation.Fatal);
        findings[0].CheckResult.Should().StartWith("structure.unexpected-worksheet-structure").And.Contain($"clq-{t.Previous}");
        findings.Count(f => f.CheckResult.StartsWith("structure.unexpected-worksheet-structure")).Should().Be(1);
    });

    [Fact]
    public Task V02Current_StabilityFindingsAreReported() => With("v02", async t =>
    {
        Edit(t.CurrentPath, ws =>
        {
            ws.Cell(7, "K").Value = Blank.Value;
            ws.Cell(8, "K").Value = "Maybe";
            ws.Cell(9, "K").CreateDataValidation().List("\"Yes\"");   // splits the shared rule
        });

        GdV01Assert.Exactly((await t.Run()).Findings,
            new GdV01ExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Error, "K7", "is empty"),
            new GdV01ExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Fatal, "K8", "is not in the allowed set"),
            new GdV01ExpectedFinding(ValidationCheck.FrozenConstraint, FindingEvaluation.Error, "K9", "differs from the template"));
    });

    [Fact]
    public Task V01Current_LastYearsStabilityRatingHasNoEffect() => With("v01", async t =>
    {
        Edit(t.PreviousPath, ws =>
        {
            ws.Cell(6, "K").Value = "No";
            ws.Cell(7, "K").Value = Blank.Value;
            ws.Cell(8, "K").Value = "Maybe";
        });

        (await t.Run()).Findings.Should().BeEmpty();
    });

    // Spaces around an id are ignored, as in RLQ and GD.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task PaddedIdLastYear_IsStillMatched(string version) =>
        ClqCrossVersionFixture.With(version, async t =>
        {
            t.SetPreviousAnswer("4", 6);
            ClqCrossVersionFixture.Edit(t.PreviousPath, ws => ws.Cell(6, t.PreviousXref).Value = "Q001 ");

            GdV01Assert.Exactly((await t.Run()).Findings,
                new GdV01ExpectedFinding(ValidationCheck.Deviation, FindingEvaluation.Information, "H6", "4 → 2"));
        });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task PaddedIdInTheResponse_IsStillMatched(string version) =>
        ClqCrossVersionFixture.With(version, async t =>
        {
            ClqCrossVersionFixture.Edit(t.CurrentPath, ws => ws.Cell(6, t.Xref).Value = " Q001 ");

            (await t.Run()).Findings.Should().BeEmpty();
        });

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public Task IdsThatDifferOnlyInASpace_AreADuplicate(string version) =>
        ClqCrossVersionFixture.With(version, async t =>
        {
            ClqCrossVersionFixture.Edit(t.CurrentPath, ws => ws.Cell(7, t.Xref).Value = "Q001 ");

            (await t.Run()).Findings.Should().Contain(f => f.Evaluation == FindingEvaluation.Fatal && f.CheckResult.Contains("Q001"));
        });
}
