using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Tasks;
using ItrqTool.Tasks.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.Validation;

namespace ItrqTool.Integration.Tests.ClqV01;

/// <summary>
/// Exact-set proof that CLQ v01 validation reads the previous response with its OWN structure file
/// (<c>previousStructureFullFilename</c>), through the real task, reader and structure gate, on the
/// production-layout 193-question baseline trio.
/// <para>
/// The previous year's v01 template differs from the current one in geometry only: one row is inserted
/// above the last chapter (row 205 → 206; every row below moves down one)
/// and the xrefId column's row-2 header changed. The question at current row 208, the last of its section
/// (previous row 209), was answered 4 last year (injected as 4 in F this year) and 2 now (|2 − 4| ≥ 2), so a
/// correctly read previous response yields exactly one cross-year deviation at H208. Read with the current
/// file, previous row 209 is the next section's header row, so the question is not read at all.
/// </para>
/// </summary>
public sealed class ClqV01PreviousStructurePerturbationTests
{
    private const string PreviousXrefHeader = "Ref (2024)";
    private const int InsertedAbove = 205;   // the last chapter row of the production layout
    private const int QuestionRow = 208;     // last question of "Business impact analysis" (section 206:207-208)

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-clqv01-previous-structure", Guid.NewGuid().ToString("N"));

    /// <summary>The production v01 structure with every row from 205 on one lower and the changed xrefId header.</summary>
    private static string PreviousStructureJson()
    {
        var root = JsonNode.Parse(File.ReadAllText(ClqTaskParameters.StructurePath("v01")))!.AsObject();
        static void Shift(JsonObject o, string key)
        {
            var row = o[key]!.GetValue<int>();
            if (row >= InsertedAbove) o[key] = row + 1;
        }
        foreach (var chapter in root["chapters"]!.AsArray())
            Shift(chapter!.AsObject(), "row");
        foreach (var section in root["sections"]!.AsArray())
        {
            Shift(section!.AsObject(), "headerRow");
            Shift(section.AsObject(), "firstDataRow");
            Shift(section.AsObject(), "lastDataRow");
        }
        root["columns"]!["xrefId"]!["header"] = PreviousXrefHeader;
        return root.ToJsonString();
    }

    /// <summary>Inserts the row above the last chapter and changes the xrefId header.</summary>
    private static void ReshapePrevious(string previousPath)
    {
        using var wb = new XLWorkbook(previousPath);
        var ws = wb.Worksheets.First();
        ws.Cell(InsertedAbove, "D").GetString().Should().Be(
            ClqTaskParameters.DeclaredHeaderNames("v01")[InsertedAbove]);
        ws.Row(InsertedAbove - 1).InsertRowsBelow(1);
        ws.Cell(2, "N").Value = PreviousXrefHeader;
        wb.Save();
    }

    private static async Task<ValidationReport> Run(
        string dir, string current, string template, string previous, string previousStructure)
    {
        var reportPath = Path.Combine(dir, "report.json");
        var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
        var task = new ControlLevelQuestionValidationV01Task(
            reader, StructureGateTestSupport.Strategies, NullLogger<ControlLevelQuestionValidationV01Task>.Instance);
        var parameters = ClqTaskParameters.For("v01");
        parameters["previousStructureFullFilename"] = previousStructure;
        var ctx = new TaskExecutionContext(
            TaskId: "validate",
            InputPaths: new Dictionary<string, string>
            {
                ["currentResponse"] = current, ["emptyTemplate"] = template, ["previousResponse"] = previous,
            },
            OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
            Logger: NullLogger.Instance,
            WorkingDirectory: dir)
        {
            Parameters = parameters,
        };

        var result = await task.ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
    }

    private static async Task InScenario(Func<string, string, string, string, string, Task> body)
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var config = ConfigLoader.Load<ClqV01Config>(
                await File.ReadAllTextAsync(Path.Combine(ClqTaskParameters.SolutionRoot(), "configs", "clq-v01-validation-config.json")),
                c => c.Validate());
            var trio = ClqV01BaselineFactory.Build(config);
            trio.Current.Questions.Single(q => q.RowNumber == QuestionRow).Answer.Should().Be("2");

            var current = trio.Current with
            {
                Questions = trio.Current.Questions
                    .Select(q => q.RowNumber == QuestionRow ? q with { PreviousAnswer = "4" } : q).ToList(),
            };
            var previous = trio.Previous with
            {
                Questions = trio.Previous.Questions
                    .Select(q => q.RowNumber == QuestionRow ? q with { Answer = "4" } : q).ToList(),
            };

            var currentPath  = Path.Combine(dir, "current.xlsx");
            var templatePath = Path.Combine(dir, "template.xlsx");
            var previousPath = Path.Combine(dir, "previous.xlsx");
            ClqV01WorkbookWriter.Write(currentPath,  config.SheetName, current);
            ClqV01WorkbookWriter.Write(templatePath, config.SheetName, trio.Template);
            ClqV01WorkbookWriter.Write(previousPath, config.SheetName, previous);
            ReshapePrevious(previousPath);

            var previousStructure = Path.Combine(dir, "clq-v01-previous.json");
            await File.WriteAllTextAsync(previousStructure, PreviousStructureJson());

            await body(dir, currentPath, templatePath, previousPath, previousStructure);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public Task PreviousReadWithItsOwnStructure_OnlyTheCrossYearDeviationIsReported() =>
        InScenario(async (dir, current, template, previous, previousStructure) =>
        {
            var report = await Run(dir, current, template, previous, previousStructure);

            report.Findings.Should().ContainSingle(
                    "only the deviation is expected; got: {0}",
                    string.Join("; ", report.Findings.Select(f => $"[{f.Evaluation}] {f.CellAddresses}: {f.CheckResult}")))
                .Which.Should().Match<ValidationFinding>(f =>
                    f.Check == ValidationCheck.Deviation &&
                    f.Evaluation == FindingEvaluation.Information &&
                    f.CellAddresses == $"H{QuestionRow}" &&
                    f.CheckResult.Contains("4 → 2"));
        });

    // Control: the same previous workbook checked against the CURRENT structure file. The changed header
    // fails the structure gate, and the shifted chapter and section headers stop the run: only these findings
    // are reported.
    [Fact]
    public Task PreviousReadWithTheCurrentStructure_StopsAtTheHeaders() =>
        InScenario(async (dir, current, template, previous, _) =>
        {
            var report = await Run(dir, current, template, previous, ClqTaskParameters.StructurePath("v01"));

            report.Findings.Should().Contain(f =>
                f.Check == ValidationCheck.Structure &&
                f.Evaluation == FindingEvaluation.Fatal &&
                f.CheckResult.StartsWith("structure.unexpected-worksheet-structure") &&
                f.CheckResult.Contains("in workbook 'previous.xlsx' does not match"));
            report.Halted.Should().BeTrue();
            report.Findings.Should().OnlyContain(f => f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Fatal);
            report.Findings.Should().Contain(f => f.CellAddresses == "D205"
                && f.CheckResult.StartsWith("Chapter header in the previous response at D205 is blank; expected '"));
        });
}
