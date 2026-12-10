using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// Exact-set proof of the optional allowed-empty answers list through the real GD validation tasks
/// (real reader, real structure gate). The fixture answers are Q1 (bare-qid, row 4, G-CO),
/// Q2:A-01 (row 11, G-ST) and Q2:A-02 (row 12, G-ST). The current response blanks H4, H11, H12 and
/// L12; the list allows Q1 and Q2:A-02 to be empty, so only Q2:A-01's blank answer is reported.
/// </summary>
public sealed class GdAllowedEmptyAnswersPerturbationTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gd-allowed-empty", Guid.NewGuid().ToString("N"));

    private static void BlankAnswers(string currentPath)
    {
        using var wb = new XLWorkbook(currentPath);
        var ws = wb.Worksheets.First();
        ws.Cell(4, "H").Value = "";
        ws.Cell(11, "H").Value = "";
        ws.Cell(12, "H").Value = "";
        ws.Cell(12, "L").Value = "";
        wb.Save();
    }

    private static string AllowedEmptyJson(string version) => $$"""
        { "questionnaire": "gd", "version": "{{version}}",
          "allowedEmptyAnswers": [ { "answer": "Q1", "reason": "computed" },
                                   { "answer": "Q2:A-02", "reason": "sum of other answers" } ] }
        """;

    private static async Task<ValidationReport> Run(IWorkflowTask task, string dir,
        string current, string template, string previous, Dictionary<string, string> parameters)
    {
        var reportPath = Path.Combine(dir, "report.json");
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
            Parameters = new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase)
        };

        var result = await task.ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
    }

    private static ClosedXmlExcelStructureReader Reader() =>
        new(NullLogger<ClosedXmlExcelStructureReader>.Instance);

    [Fact]
    public async Task V02PrevV01_ListedBlankAnswers_OnlyTheUnlistedOneIsReported()
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            var previous = Path.Combine(dir, "previous.xlsx");
            GdV02PrevV01BaselineFactory.WriteCurrent(current);
            GdV02PrevV01BaselineFactory.WriteTemplate(template);
            GdV02PrevV01BaselineFactory.WritePrevious(previous);
            BlankAnswers(current);

            var currentStructure  = Path.Combine(dir, "gd-v02.json");
            var previousStructure = Path.Combine(dir, "gd-v01.json");
            var list              = Path.Combine(dir, "allowed-empty.json");
            await File.WriteAllTextAsync(currentStructure,  GdV02PrevV01BaselineFactory.SyntheticCurrentStructureJson);
            await File.WriteAllTextAsync(previousStructure, GdV02PrevV01BaselineFactory.SyntheticPreviousStructureJson);
            await File.WriteAllTextAsync(list, AllowedEmptyJson("v02"));

            var report = await Run(
                new GeneralDataValidationV02PrevV01Task(Reader(), [new SchemaVerificationStrategyV1()],
                    NullLogger<GeneralDataValidationV02PrevV01Task>.Instance),
                dir, current, template, previous, new Dictionary<string, string>
                {
                    ["currentStructureFullFilename"]      = currentStructure,
                    ["previousStructureFullFilename"]     = previousStructure,
                    ["deviationThreshold"]                = "0.25",
                    ["materialChangeExplanationTriggers"] = "Yes",
                    ["allowedEmptyAnswersFullFilename"]   = list,
                });

            GdV01Assert.Exactly(report.Findings,
                new GdV01ExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Error, "H11", "Missing data."));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task V01_ListedBlankAnswers_OnlyTheUnlistedOneIsReported()
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var current  = Path.Combine(dir, "current.xlsx");
            var template = Path.Combine(dir, "template.xlsx");
            var previous = Path.Combine(dir, "previous.xlsx");
            GdV01BaselineFactory.WriteCurrent(current);
            GdV01BaselineFactory.WriteTemplate(template);
            GdV01BaselineFactory.WritePrevious(previous);
            BlankAnswers(current);

            var structure = Path.Combine(dir, "gd-v01.json");
            var list      = Path.Combine(dir, "allowed-empty.json");
            await File.WriteAllTextAsync(structure, GdV01BaselineFactory.SyntheticStructureJson);
            await File.WriteAllTextAsync(list, AllowedEmptyJson("v01"));

            var report = await Run(
                new GeneralDataValidationV01Task(Reader(), [new SchemaVerificationStrategyV1()],
                    NullLogger<GeneralDataValidationV01Task>.Instance),
                dir, current, template, previous, new Dictionary<string, string>
                {
                    ["currentStructureFullFilename"]    = structure,
                    ["previousStructureFullFilename"]   = structure,
                    ["deviationThreshold"]              = "0.25",
                    ["allowedEmptyAnswersFullFilename"] = list,
                });

            GdV01Assert.Exactly(report.Findings,
                new GdV01ExpectedFinding(ValidationCheck.MissingResponse, FindingEvaluation.Error, "H11", "Missing data."));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
