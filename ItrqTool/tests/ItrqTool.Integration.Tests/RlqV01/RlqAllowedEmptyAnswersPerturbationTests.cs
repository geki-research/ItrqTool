using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.RlqV02;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.RlqV01;

/// <summary>
/// Exact-set proof of the optional allowed-empty answers list through the real RLQ validation tasks
/// (v01 and v02; real reader, real structure gate) on the clean baseline trio. The list names x3, the
/// multi-row question (anchor row 8, rows 8–10 each request an explanation in I); x1 (row 6) is not
/// listed. Each test blanks cells of the current response and asserts the WHOLE report.
/// </summary>
public sealed class RlqAllowedEmptyAnswersPerturbationTests
{
    private const string Sheet = RlqV01WorkbookWriter.SheetName;

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-rlq-allowed-empty", Guid.NewGuid().ToString("N"));

    private static string AllowedEmptyJson(string version, string answer) => $$"""
        { "questionnaire": "rlq", "version": "{{version}}",
          "allowedEmptyAnswers": [ { "answer": "{{answer}}", "reason": "calculated elsewhere" } ] }
        """;

    private static IWorkflowTask MakeTask(string version)
    {
        var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
        return version == "v01"
            ? new RiskLevelQuestionValidationV01Task(reader, StructureGateTestSupport.Strategies,
                NullLogger<RiskLevelQuestionValidationV01Task>.Instance)
            : new RiskLevelQuestionValidationV02Task(reader, StructureGateTestSupport.Strategies,
                NullLogger<RiskLevelQuestionValidationV02Task>.Instance);
    }

    private sealed record Run(TaskResult Result, ValidationReport? Report);

    /// <summary>
    /// Writes the baseline trio, applies <paramref name="cells"/> (address → value, "" blanks it) to the
    /// current response, and runs the task with the list naming <paramref name="listed"/> (null = no list).
    /// </summary>
    private static async Task<Run> Execute(string version, string? listed, params (string Cell, string Value)[] cells)
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var current   = Path.Combine(dir, "current.xlsx");
            var template  = Path.Combine(dir, "template.xlsx");
            var previous  = Path.Combine(dir, "previous.xlsx");
            var structure = Path.Combine(dir, "structure.json");
            var list      = Path.Combine(dir, "allowed-empty.json");
            var report    = Path.Combine(dir, "report.json");

            Dictionary<string, string> parameters;
            if (version == "v01")
            {
                RlqV01BaselineFactory.WriteCurrent(current);
                RlqV01BaselineFactory.WriteTemplate(template);
                RlqV01BaselineFactory.WritePrevious(previous);
                await File.WriteAllTextAsync(structure, RlqV01BaselineFactory.SyntheticStructureJson);
                parameters = RlqV01BaselineFactory.TaskParameters(structure);
            }
            else
            {
                RlqV02BaselineFactory.WriteCurrent(current);
                RlqV02BaselineFactory.WriteTemplate(template);
                RlqV02BaselineFactory.WritePrevious(previous);
                await File.WriteAllTextAsync(structure, RlqV02BaselineFactory.SyntheticStructureJson);
                parameters = RlqV02BaselineFactory.TaskParameters(structure);
            }
            if (listed is not null)
            {
                await File.WriteAllTextAsync(list, AllowedEmptyJson(version, listed));
                parameters["allowedEmptyAnswersFullFilename"] = list;
            }

            using (var wb = new XLWorkbook(current))
            {
                var ws = wb.Worksheet(Sheet);
                foreach (var (cell, value) in cells)
                    ws.Cell(cell).Value = value;
                wb.Save();
            }

            var ctx = new TaskExecutionContext(
                TaskId: "validate",
                InputPaths: new Dictionary<string, string>
                {
                    ["currentResponse"] = current, ["emptyTemplate"] = template, ["previousResponse"] = previous,
                },
                OutputPaths: new Dictionary<string, string> { ["report"] = report },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = parameters,
            };

            var result = await MakeTask(version).ExecuteAsync(ctx, CancellationToken.None);
            return new Run(result, File.Exists(report)
                ? ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(report))
                : null);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static IReadOnlyList<(ValidationCheck, string)> Findings(Run run)
    {
        run.Result.Succeeded.Should().BeTrue(string.Join(" | ", run.Result.Messages.Select(m => m.Text)));
        run.Report!.Halted.Should().BeNull();
        return run.Report.Findings.Select(f => (f.Check, f.CellAddresses)).ToList();
    }

    private static readonly (string, string)[] BlankX3AnswerMaterialChangeAndExplanations =
        [("H8", ""), ("L8", ""), ("K8", ""), ("K9", ""), ("K10", "")];

    // Control: without the list, every blanked cell is reported.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task WithoutList_EveryBlankCellIsReported(string version)
    {
        var findings = Findings(await Execute(version, listed: null,
            [.. BlankX3AnswerMaterialChangeAndExplanations, ("H6", "")]));

        findings.Should().BeEquivalentTo(new[]
        {
            (ValidationCheck.MissingResponse, "H8"), (ValidationCheck.MissingResponse, "L8"),
            (ValidationCheck.MissingResponse, "K8"), (ValidationCheck.MissingResponse, "K9"),
            (ValidationCheck.MissingResponse, "K10"), (ValidationCheck.MissingResponse, "H6"),
        });
    }

    // x3 listed with H, L and its requested explanations blank → only the unlisted x1's blank H6.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task Listed_BlankAnswerMaterialChangeAndExplanations_OnlyTheUnlistedQuestionIsReported(string version)
    {
        var findings = Findings(await Execute(version, listed: "x3",
            [.. BlankX3AnswerMaterialChangeAndExplanations, ("H6", "")]));

        findings.Should().Equal((ValidationCheck.MissingResponse, "H6"));
    }

    // x3 listed, H filled, K8 blank → the explanation is required again.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task Listed_FilledAnswer_BlankExplanation_IsReported(string version)
    {
        var findings = Findings(await Execute(version, listed: "x3", ("K8", "")));

        findings.Should().Equal((ValidationCheck.MissingResponse, "K8"));
    }

    // x3 listed, H filled, L blank → L stays exempt (it does not depend on H).
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task Listed_FilledAnswer_BlankMaterialChange_IsNotReported(string version)
    {
        Findings(await Execute(version, listed: "x3", ("L8", ""))).Should().BeEmpty();
    }

    // v02: the M-required-by-L rule is not exempted — L8 "Yes" with M8 blank is still reported.
    [Fact]
    public async Task V02_Listed_MaterialChangeYes_BlankHowExplanation_IsStillReported()
    {
        var findings = Findings(await Execute("v02", listed: "x3", ("H8", ""), ("L8", "Yes"), ("M8", "")));

        findings.Should().Equal((ValidationCheck.ConditionalRequirement, "M8"));
    }

    // A key the empty template does not have fails the task; RLQ keys are bare XrefIds.
    [Theory]
    [InlineData("v01", "x9")]
    [InlineData("v02", "x9")]
    [InlineData("v01", "x3:A-01")]
    [InlineData("v02", "x3:A-01")]
    public async Task ListedKeyNotInTemplate_FailsTheTask(string version, string listed)
    {
        var run = await Execute(version, listed);

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error
            && m.Text.Contains($"not in the empty template: {listed}."));
        run.Report.Should().BeNull();
    }
}
