using System.Globalization;
using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Integration.Tests.RlqV01;
using ItrqTool.Integration.Tests.RlqV02;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.RlqV02PrevV01;

/// <summary>
/// Exact-set proofs for <c>RiskLevelQuestionValidation_v02_prev_v01</c> through the real task, reader and
/// structure gate: v02 current response and template (<see cref="RlqV02BaselineFactory"/>), v01 previous
/// response (<see cref="RlqV01BaselineFactory"/>). The two fixtures hold the same questions x1–x4 (rows 6, 7,
/// 8–10 and 13) with the same answers, so the clean trio has no findings.
/// </summary>
public sealed class RlqV02PrevV01PerturbationTests
{
    private const string Outages = "How many outages did the critical systems have?";
    private const string Backups = "Describe the backup concept of the unit in detail.";

    private sealed record Trio(string Dir, string Current, string Template, string Previous)
    {
        public async Task<ValidationReport> Run()
        {
            var structure         = Path.Combine(Dir, "current-structure.json");
            var previousStructure = Path.Combine(Dir, "previous-structure.json");
            var reportPath        = Path.Combine(Dir, "report.json");
            await File.WriteAllTextAsync(structure, RlqV02BaselineFactory.SyntheticStructureJson);
            await File.WriteAllTextAsync(previousStructure, RlqV01BaselineFactory.SyntheticStructureJson);

            var task = new RiskLevelQuestionValidationV02PrevV01Task(
                new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance),
                [new SchemaVerificationStrategyV1()], NullLogger<RiskLevelQuestionValidationV02PrevV01Task>.Instance);
            var result = await task.ExecuteAsync(new TaskExecutionContext(
                "validate",
                new Dictionary<string, string>
                {
                    ["currentResponse"] = Current, ["emptyTemplate"] = Template, ["previousResponse"] = Previous,
                },
                new Dictionary<string, string> { ["report"] = reportPath }, NullLogger.Instance, Dir)
            {
                Parameters = RlqV02BaselineFactory.TaskParameters(structure, previousStructure),
            }, CancellationToken.None);

            result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
            return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
        }
    }

    private static async Task WithTrio(Func<Trio, Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-rlqv02prevv01", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var trio = new Trio(dir,
                Path.Combine(dir, "current.xlsx"), Path.Combine(dir, "template.xlsx"), Path.Combine(dir, "previous.xlsx"));
            RlqV02BaselineFactory.WriteCurrent(trio.Current);
            RlqV02BaselineFactory.WriteTemplate(trio.Template);
            RlqV01BaselineFactory.WritePrevious(trio.Previous);
            await body(trio);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static void Edit(string path, Action<IXLWorksheet> edit)
    {
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheets.First());
        wb.Save();
    }

    private static GdV01ExpectedFinding Deviation(string address) =>
        new(ValidationCheck.Deviation, FindingEvaluation.Information, address, "");

    [Fact]
    public Task CleanTrio_NoFindings() => WithTrio(async t =>
    {
        var report = await t.Run();

        report.Findings.Should().BeEmpty();
        report.Halted.Should().BeNull();
    });

    // Non-vacuity of the clean trio: every one of the four questions is read in both years and matched.
    [Fact]
    public Task EveryPreviousAnswerChanged_EveryQuestionDeviates() => WithTrio(async t =>
    {
        Edit(t.Previous, ws => { foreach (var row in new[] { 6, 7, 8, 13 }) ws.Cell(row, "H").Value = 100; });

        GdV01Assert.Exactly((await t.Run()).Findings,
            Deviation("H6"), Deviation("H7"), Deviation("H8"), Deviation("H13"));
    });

    [Fact]
    public Task AuditorRewordedQuestion_DeviationStillReported() => WithTrio(async t =>
    {
        Edit(t.Current,  ws => { ws.Cell(13, "D").Value = Outages; ws.Cell(13, "H").Value = 8; });
        Edit(t.Template, ws => ws.Cell(13, "D").Value = Outages);

        GdV01Assert.Exactly((await t.Run()).Findings, Deviation("H13"));
    });

    // The responding unit changed or emptied the text itself: one warning at the text cell and nothing else.
    [Theory]
    [InlineData(Outages, "Actual (response): How·many·outages")]
    [InlineData("", "Actual (response): (empty)")]
    public Task QuestionTextChangedInTheResponse_OneWarning(string text, string expected) => WithTrio(async t =>
    {
        Edit(t.Current, ws => ws.Cell(13, "D").Value = text);

        GdV01Assert.Exactly((await t.Run()).Findings,
            new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Warning, "D13", expected));
    });

    // x1 and x2 swapped their wording since last year. Text matching would report a conflict and skip both
    // (RlqV02IdAlignerTests); by XrefId, x1 is compared with last year's x1.
    [Fact]
    public Task WordingSwappedBetweenTwoIds_ComparedByXrefId() => WithTrio(async t =>
    {
        foreach (var path in new[] { t.Current, t.Template })
            Edit(path, ws => { ws.Cell(6, "D").Value = Outages; ws.Cell(7, "D").Value = Backups; });
        Edit(t.Previous, ws =>
        {
            ws.Cell(6, "D").Value = Backups;
            ws.Cell(7, "D").Value = Outages;
            ws.Cell(6, "H").Value = 4;   // current x1 = 1
        });

        GdV01Assert.Exactly((await t.Run()).Findings, Deviation("H6"));
    });

    // The lifted previous answer keeps its native number: read under de-DE, 1.5 renders as "1,5", which a text
    // comparison would take for 15.
    [Fact]
    public Task CommaDecimalAnswers_ComparedAsNumbers() => WithTrio(async t =>
    {
        foreach (var path in new[] { t.Current, t.Template })
            Edit(path, ws =>
            {
                foreach (var row in new[] { 6, 7, 8, 13 })
                    ws.Cell(row, "H").GetDataValidation().Decimal.Between(0, 100);
            });
        Edit(t.Current,  ws => { ws.Cell(8, "H").Value = 3.75; ws.Cell(13, "H").Value = 1.55; });
        Edit(t.Previous, ws => { ws.Cell(8, "H").Value = 2.5;  ws.Cell(13, "H").Value = 1.5; });

        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            // x3: +50 % → reported with both values in comma form; x4: +3 % → not reported.
            var findings = (await t.Run()).Findings;
            GdV01Assert.Exactly(findings, Deviation("H8"));
            findings[0].CheckResult.Should().Contain("3,75").And.Contain("2,5");
        }
        finally { CultureInfo.CurrentCulture = culture; }
    });

    [Fact]
    public Task BlankXrefIdInPrevious_HaltsWithOneFatalAtTheV01Column() => WithTrio(async t =>
    {
        Edit(t.Previous, ws => ws.Cell(6, "Q").Value = "");

        var report = await t.Run();

        report.Halted.Should().BeTrue();
        GdV01Assert.Exactly(report.Findings,
            new GdV01ExpectedFinding(ValidationCheck.Structure, FindingEvaluation.Fatal, "Q6", "the previous response"));
    });

    // A v02 workbook given as the previous response fails the v01 header check, and its keys (R) are not where
    // v01 has them (Q), so the run halts on Fatal findings only.
    [Fact]
    public Task V02WorkbookAsPrevious_IsReportedAsUnexpectedStructure() => WithTrio(async t =>
    {
        RlqV02BaselineFactory.WritePrevious(t.Previous);

        var report = await t.Run();

        report.Halted.Should().BeTrue();
        report.Findings.Should().OnlyContain(f => f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Fatal);
        report.Findings[0].CheckResult.Should().Contain("rlq-v01");
    });

    [Fact]
    public Task MaterialChangeYesWithoutExplanation_IsReportedAtM() => WithTrio(async t =>
    {
        Edit(t.Current, ws => { ws.Cell(6, "L").Value = "Yes"; ws.Cell(6, "M").Value = ""; });

        GdV01Assert.Exactly((await t.Run()).Findings,
            new GdV01ExpectedFinding(ValidationCheck.ConditionalRequirement, FindingEvaluation.Error, "M6", ""));
    });
}
