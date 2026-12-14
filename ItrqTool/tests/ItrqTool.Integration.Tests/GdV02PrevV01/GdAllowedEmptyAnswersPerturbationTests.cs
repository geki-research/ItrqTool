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
/// Q2:A-01 (row 11, G-ST) and Q2:A-02 (row 12, G-ST); rows 4 and 11 request an explanation (I). The
/// list allows Q1 and Q2:A-02 to be empty; each test blanks cells of the current response.
/// </summary>
public sealed class GdAllowedEmptyAnswersPerturbationTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gd-allowed-empty", Guid.NewGuid().ToString("N"));

    private static void Blank(string currentPath, string[] cells)
    {
        using var wb = new XLWorkbook(currentPath);
        var ws = wb.Worksheets.First();
        foreach (var cell in cells)
            ws.Cell(cell).Value = "";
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

    private static GdV01ExpectedFinding MissingData(string cell) =>
        new(ValidationCheck.MissingResponse, FindingEvaluation.Error, cell, "Missing data.");

    private static GdV01ExpectedFinding MissingExplanation(string cell) =>
        new(ValidationCheck.MissingResponse, FindingEvaluation.Error, cell,
            $"An explanation was requested but the current explanation at {cell} is missing.");

    /// <summary>Runs the task of <paramref name="task"/> with the list on a current response whose <paramref name="blankCells"/> are empty.</summary>
    private static async Task<IReadOnlyList<ValidationFinding>> Findings(string task, params string[] blankCells)
    {
        var dir = TempDir();
        Directory.CreateDirectory(dir);
        try
        {
            var report = task == V01 ? await RunV01(dir, blankCells) : await RunV02PrevV01(dir, blankCells);
            return report.Findings;
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static async Task<ValidationReport> RunV02PrevV01(string dir, string[] blankCells)
    {
        var current  = Path.Combine(dir, "current.xlsx");
        var template = Path.Combine(dir, "template.xlsx");
        var previous = Path.Combine(dir, "previous.xlsx");
        GdV02PrevV01BaselineFactory.WriteCurrent(current);
        GdV02PrevV01BaselineFactory.WriteTemplate(template);
        GdV02PrevV01BaselineFactory.WritePrevious(previous);
        Blank(current, blankCells);

        var currentStructure  = Path.Combine(dir, "gd-v02.json");
        var previousStructure = Path.Combine(dir, "gd-v01.json");
        var list              = Path.Combine(dir, "allowed-empty.json");
        await File.WriteAllTextAsync(currentStructure,  GdV02PrevV01BaselineFactory.SyntheticCurrentStructureJson);
        await File.WriteAllTextAsync(previousStructure, GdV02PrevV01BaselineFactory.SyntheticPreviousStructureJson);
        await File.WriteAllTextAsync(list, AllowedEmptyJson("v02"));

        return await Run(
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
    }

    private static async Task<ValidationReport> RunV01(string dir, string[] blankCells)
    {
        var current  = Path.Combine(dir, "current.xlsx");
        var template = Path.Combine(dir, "template.xlsx");
        var previous = Path.Combine(dir, "previous.xlsx");
        GdV01BaselineFactory.WriteCurrent(current);
        GdV01BaselineFactory.WriteTemplate(template);
        GdV01BaselineFactory.WritePrevious(previous);
        Blank(current, blankCells);

        var structure = Path.Combine(dir, "gd-v01.json");
        var list      = Path.Combine(dir, "allowed-empty.json");
        await File.WriteAllTextAsync(structure, GdV01BaselineFactory.SyntheticStructureJson);
        await File.WriteAllTextAsync(list, AllowedEmptyJson("v01"));

        return await Run(
            new GeneralDataValidationV01Task(Reader(), [new SchemaVerificationStrategyV1()],
                NullLogger<GeneralDataValidationV01Task>.Instance),
            dir, current, template, previous, new Dictionary<string, string>
            {
                ["currentStructureFullFilename"]    = structure,
                ["previousStructureFullFilename"]   = structure,
                ["deviationThreshold"]              = "0.25",
                ["allowedEmptyAnswersFullFilename"] = list,
            });
    }

    private const string V01 = "v01";
    private const string V02PrevV01 = "v02_prev_v01";

    [Theory]
    [InlineData(V01)]
    [InlineData(V02PrevV01)]
    public async Task ListedBlankAnswers_OnlyTheUnlistedOneIsReported(string task)
    {
        var findings = await Findings(task, "H4", "H11", "H12", "L12");

        GdV01Assert.Exactly(findings, MissingData("H11"));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02PrevV01)]
    public async Task ListedBlankAnswer_NeedsNoExplanation_TheUnlistedOneDoes(string task)
    {
        // Rows 4 (listed) and 11 (not listed) both request an explanation; answer and explanation are blank.
        var findings = await Findings(task, "H4", "K4", "H11", "K11");

        GdV01Assert.Exactly(findings, MissingData("H11"), MissingExplanation("K11"));
    }

    [Theory]
    [InlineData(V01)]
    [InlineData(V02PrevV01)]
    public async Task ListedAnswerThatIsFilled_StillNeedsItsExplanation(string task)
    {
        var findings = await Findings(task, "K4");

        GdV01Assert.Exactly(findings, MissingExplanation("K4"));
    }
}
