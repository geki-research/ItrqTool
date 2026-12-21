using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Integration.Tests.RlqV02;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.RlqV01;

/// <summary>
/// RiskLevelQuestionValidation_v01 and _v02 match questions across years by XrefId only (PO decision
/// 2026-12-21). Each case moves an answer past the deviation threshold on a question whose wording alone would
/// pair it with another previous question, or with none; before the change these deviations were skipped
/// without a finding. Exact sets through the real tasks, reader and structure gate, on the clean baseline trio
/// (x1 row 6 = 1, x2 row 7 = 2, x4 row 13 = 4).
/// </summary>
public sealed class RlqCrossYearByXrefIdPerturbationTests
{
    private const string Outages = "How many outages did the critical systems have?";
    private const string Backups = "Describe the backup concept of the unit in detail.";

    private static GdV01ExpectedFinding Deviation(string address) =>
        new(ValidationCheck.Deviation, FindingEvaluation.Information, address, "");

    private static IWorkflowTask MakeTask(string version)
    {
        var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
        return version == "v01"
            ? new RiskLevelQuestionValidationV01Task(reader, StructureGateTestSupport.Strategies,
                NullLogger<RiskLevelQuestionValidationV01Task>.Instance)
            : new RiskLevelQuestionValidationV02Task(reader, StructureGateTestSupport.Strategies,
                NullLogger<RiskLevelQuestionValidationV02Task>.Instance);
    }

    private static void Edit(string path, Action<IXLWorksheet> edit)
    {
        using var wb = new XLWorkbook(path);
        edit(wb.Worksheets.First());
        wb.Save();
    }

    private static async Task<IReadOnlyList<ValidationFinding>> Run(
        string version, Action<IXLWorksheet> current, Action<IXLWorksheet> template, Action<IXLWorksheet> previous)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ItrqTool-rlq-by-xrefid", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var currentPath  = Path.Combine(dir, "current.xlsx");
            var templatePath = Path.Combine(dir, "template.xlsx");
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var structure    = Path.Combine(dir, "structure.json");
            var report       = Path.Combine(dir, "report.json");

            Dictionary<string, string> parameters;
            if (version == "v01")
            {
                RlqV01BaselineFactory.WriteCurrent(currentPath);
                RlqV01BaselineFactory.WriteTemplate(templatePath);
                RlqV01BaselineFactory.WritePrevious(previousPath);
                await File.WriteAllTextAsync(structure, RlqV01BaselineFactory.SyntheticStructureJson);
                parameters = RlqV01BaselineFactory.TaskParameters(structure);
            }
            else
            {
                RlqV02BaselineFactory.WriteCurrent(currentPath);
                RlqV02BaselineFactory.WriteTemplate(templatePath);
                RlqV02BaselineFactory.WritePrevious(previousPath);
                await File.WriteAllTextAsync(structure, RlqV02BaselineFactory.SyntheticStructureJson);
                parameters = RlqV02BaselineFactory.TaskParameters(structure);
            }
            Edit(currentPath, current);
            Edit(templatePath, template);
            Edit(previousPath, previous);

            var result = await MakeTask(version).ExecuteAsync(new TaskExecutionContext(
                "validate",
                new Dictionary<string, string>
                {
                    ["currentResponse"] = currentPath, ["emptyTemplate"] = templatePath, ["previousResponse"] = previousPath,
                },
                new Dictionary<string, string> { ["report"] = report }, NullLogger.Instance, dir)
            {
                Parameters = parameters,
            }, CancellationToken.None);

            result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
            return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(report)).Findings;
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // The auditor swapped the wording of x1 and x2: each text fits the other id's previous question.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task WordingSwappedBetweenTwoIds_ComparedByXrefId(string version)
    {
        static void Swapped(IXLWorksheet ws) { ws.Cell(6, "D").Value = Outages; ws.Cell(7, "D").Value = Backups; }

        var findings = await Run(version, Swapped, Swapped, ws =>
        {
            ws.Cell(6, "D").Value = Backups;
            ws.Cell(7, "D").Value = Outages;
            ws.Cell(6, "H").Value = 4;   // current x1 = 1
        });

        GdV01Assert.Exactly(findings, Deviation("H6"));
        findings[0].CheckResult.Should().Contain("(1)").And.Contain("(4)", "x1 is compared with last year's x1");
    }

    // The responding unit rewrote the question text: it fits neither the template nor last year's wording.
    // The change is reported against the template, and the answer is still compared with last year's.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task QuestionTextRewrittenInTheResponse_AlteredTextAndDeviation(string version)
    {
        var findings = await Run(version,
            ws => { ws.Cell(13, "D").Value = Outages; ws.Cell(13, "H").Value = 8; },
            ws => ws.Cell(13, "D").Value = Backups,
            ws => ws.Cell(13, "D").Value = Backups);

        GdV01Assert.Exactly(findings,
            new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Warning, "D13", "question text"),
            Deviation("H13"));
    }

    // Only the text changes (or is emptied): one warning at the text cell and nothing else.
    [Theory]
    [InlineData("v01", "Other text", "Actual (response): Other·text")]
    [InlineData("v02", "Other text", "Actual (response): Other·text")]
    [InlineData("v01", "", "Actual (response): (empty)")]
    [InlineData("v02", "", "Actual (response): (empty)")]
    public async Task QuestionTextChangedInTheResponse_OneWarning(string version, string text, string expected)
    {
        var findings = await Run(version, ws => ws.Cell(13, "D").Value = text, _ => { }, _ => { });

        GdV01Assert.Exactly(findings,
            new GdV01ExpectedFinding(ValidationCheck.FrozenValue, FindingEvaluation.Warning, "D13", expected));
    }

    // The two questions share one wording and stood in the other order last year, so the text cannot tell
    // which is which.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task SameWordingTwiceInAnotherOrder_ComparedByXrefId(string version)
    {
        static void SameWording(IXLWorksheet ws)
        {
            foreach (var row in new[] { 6, 7 }) { ws.Cell(row, "C").Value = ""; ws.Cell(row, "D").Value = Outages; }
        }
        var xref = version == "v01" ? "Q" : "R";

        var findings = await Run(version, SameWording, SameWording, ws =>
        {
            SameWording(ws);
            ws.Cell(6, xref).Value = "x2";
            ws.Cell(6, "H").Value  = 2;    // unchanged: current x2 = 2
            ws.Cell(7, xref).Value = "x1";
            ws.Cell(7, "H").Value  = 10;   // current x1 = 1
        });

        GdV01Assert.Exactly(findings, Deviation("H6"));
        findings[0].CheckResult.Should().Contain("(1)").And.Contain("(10)", "x1 is compared with last year's x1");
    }
}
