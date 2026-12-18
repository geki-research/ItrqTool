using System.IO;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.ClqV01;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Tasks;
using ItrqTool.Tasks.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.ControlLevelQuestionValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.ClqV02;

/// <summary>
/// Exact-set proof of the optional allowed-empty answers list through the real CLQ validation tasks (v01 and
/// v02; real reader, real structure gate) on the production-layout 193-question baseline trio, which yields no
/// findings. The list names the first and third questions (A, C); the second (B) is not listed. One run per
/// version covers every case (the trio is large, so each run costs about a minute) and asserts the WHOLE report.
/// </summary>
public sealed class ClqAllowedEmptyAnswersPerturbationTests
{
    private const string AnswerColumn = "H";

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-clq-allowed-empty", Guid.NewGuid().ToString("N"));

    private static string LegacyConfigPath(string version) =>
        Path.Combine(ClqTaskParameters.SolutionRoot(), "configs", $"clq-{version}-validation-config.json");

    private sealed record Run(TaskResult Result, ValidationReport? Report, int RowA, int RowB, int RowC);

    /// <summary>
    /// Writes the baseline trio with the current response's question A's answer and (v02) stability rating
    /// blank, B's answer blank and C's answer outside the allowed set, and runs the task with the list naming
    /// A and C, or <paramref name="listedKey"/> when given.
    /// </summary>
    private static async Task<Run> Execute(string version, string? listedKey = null)
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            var previous = Path.Combine(dir, "previous.xlsx");
            var list     = Path.Combine(dir, "allowed-empty.json");
            var report   = Path.Combine(dir, "report.json");
            var json     = await File.ReadAllTextAsync(LegacyConfigPath(version));
            var reader   = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);

            int rowA, rowB, rowC;
            string xrefA, xrefC;
            IWorkflowTask task;
            if (version == "v01")
            {
                var config = ConfigLoader.Load<ClqV01Config>(json, c => c.Validate());
                var trio = ClqV01BaselineFactory.Build(config);
                var (a, b, c) = (trio.Current.Questions[0], trio.Current.Questions[1], trio.Current.Questions[2]);
                (rowA, rowB, rowC, xrefA, xrefC) = (a.RowNumber, b.RowNumber, c.RowNumber, a.XrefId, c.XrefId);
                var questions = trio.Current.Questions.Select(q =>
                    q.RowNumber == rowA || q.RowNumber == rowB ? q with { Answer = "" }
                    : q.RowNumber == rowC ? q with { Answer = "X" }
                    : q).ToList();
                ClqV01WorkbookWriter.Write(current,  config.SheetName, trio.Current with { Questions = questions });
                ClqV01WorkbookWriter.Write(template, config.SheetName, trio.Template);
                ClqV01WorkbookWriter.Write(previous, config.SheetName, trio.Previous);
                task = new ControlLevelQuestionValidationV01Task(reader, StructureGateTestSupport.Strategies,
                    NullLogger<ControlLevelQuestionValidationV01Task>.Instance);
            }
            else
            {
                var config = ConfigLoader.Load<ControlLevelQuestionValidationV02Config>(json, c => c.Validate());
                var trio = ClqV02BaselineFactory.Build(config);
                var (a, b, c) = (trio.Current.Questions[0], trio.Current.Questions[1], trio.Current.Questions[2]);
                (rowA, rowB, rowC, xrefA, xrefC) = (a.RowNumber, b.RowNumber, c.RowNumber, a.XrefId, c.XrefId);
                var questions = trio.Current.Questions.Select(q =>
                    q.RowNumber == rowA ? q with { Answer = "", AnswerStability = "" }
                    : q.RowNumber == rowB ? q with { Answer = "" }
                    : q.RowNumber == rowC ? q with { Answer = "X" }
                    : q).ToList();
                ClqV02WorkbookWriter.Write(current,  config.SheetName, trio.Current with { Questions = questions });
                ClqV02WorkbookWriter.Write(template, config.SheetName, trio.Template);
                ClqV02WorkbookWriter.Write(previous, config.SheetName, trio.Previous);
                task = new ControlLevelQuestionValidationV02Task(reader, StructureGateTestSupport.Strategies,
                    NullLogger<ControlLevelQuestionValidationV02Task>.Instance);
            }

            var entries = listedKey is null
                ? $"{{ \"answer\": \"{xrefA}\", \"reason\": \"calculated elsewhere\" }}, {{ \"answer\": \"{xrefC}\" }}"
                : $"{{ \"answer\": \"{listedKey}\" }}";
            await File.WriteAllTextAsync(list,
                $"{{ \"questionnaire\": \"clq\", \"version\": \"{version}\", \"allowedEmptyAnswers\": [ {entries} ] }}");
            var parameters = ClqTaskParameters.For(version);
            parameters["allowedEmptyAnswersFullFilename"] = list;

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

            var result = await task.ExecuteAsync(ctx, CancellationToken.None);
            return new Run(result, File.Exists(report)
                ? ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(report))
                : null, rowA, rowB, rowC);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static IReadOnlyList<(ValidationCheck, FindingEvaluation, string)> Findings(Run run)
    {
        run.Result.Succeeded.Should().BeTrue(string.Join(" | ", run.Result.Messages.Select(m => m.Text)));
        return run.Report!.Findings.Select(f => (f.Check, f.Evaluation, f.CellAddresses)).ToList();
    }

    // A (listed): blank answer and v02 stability rating → nothing. B (unlisted): blank answer → reported.
    // C (listed): answer outside the allowed set → still reported (only a BLANK cell is allowed).
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task Listed_BlankCellsAreNotReported_UnlistedAndNotAllowedValuesAre(string version)
    {
        var run = await Execute(version);

        Findings(run).Should().BeEquivalentTo(new[]
        {
            (ValidationCheck.MissingResponse, FindingEvaluation.Error, $"{AnswerColumn}{run.RowB}"),
            (ValidationCheck.MissingResponse, FindingEvaluation.Fatal, $"{AnswerColumn}{run.RowC}"),
        });
    }

    // A key the empty template does not have fails the task; CLQ keys are bare XrefIds.
    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public async Task ListedKeyNotInTemplate_FailsTheTask(string version)
    {
        var run = await Execute(version, listedKey: "NOT-IN-TEMPLATE-99");

        run.Result.Succeeded.Should().BeFalse();
        run.Result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error
            && m.Text.Contains("not in the empty template: NOT-IN-TEMPLATE-99."));
        run.Report.Should().BeNull();
    }
}
