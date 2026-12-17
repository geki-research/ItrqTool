using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Tasks;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.GdV01;

/// <summary>
/// Exact-set proof that GD v01 validation reads the previous response with its OWN structure file
/// (<c>previousStructureFullFilename</c>), through the real task, reader and structure gate.
/// <para>
/// The previous year's v01 template differs from the current one in geometry only: one row is
/// inserted above the G-ST section (G-ST header 10 → 11, Q2:A-01 row 11 → 12) and the xrefId column's
/// row-2 header text changed. The previous Q2:A-01 answer is 4 against the current 2, so a correctly
/// read previous response yields exactly one cross-year deviation at H11.
/// </para>
/// </summary>
public sealed class GdV01PreviousStructurePerturbationTests
{
    private const string HeaderSuffix = " (2024)";

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-gdv01-previous-structure", Guid.NewGuid().ToString("N"));

    private static string XrefIdHeader() =>
        JsonNode.Parse(GdV01BaselineFactory.SyntheticStructureJson)!["columns"]!["xrefId"]!["header"]!.GetValue<string>();

    /// <summary>The synthetic v01 structure with G-ST one row lower and the changed xrefId header.</summary>
    private static string PreviousStructureJson()
    {
        var root = JsonNode.Parse(GdV01BaselineFactory.SyntheticStructureJson)!.AsObject();
        var gSt = root["sections"]!.AsArray()[1]!.AsObject();
        gSt["expectedName"]!.GetValue<string>().Should().Be("G-ST");
        gSt["headerRow"]    = 11;
        gSt["firstDataRow"] = 12;
        gSt["lastDataRow"]  = 44;
        root["columns"]!["xrefId"]!["header"] = XrefIdHeader() + HeaderSuffix;
        return root.ToJsonString();
    }

    /// <summary>Shifts G-ST one row down, changes the xrefId header and sets Q2:A-01's answer to 4.</summary>
    private static void ReshapePrevious(string previousPath)
    {
        using var wb = new XLWorkbook(previousPath);
        var ws = wb.Worksheets.First();
        ws.Row(9).InsertRowsBelow(1);
        ws.Cell(2, "Q").Value = XrefIdHeader() + HeaderSuffix;
        ws.Cell(12, "H").Value = 4;
        wb.Save();
    }

    private static async Task<ValidationReport> Run(
        string dir, string current, string template, string previous,
        string currentStructure, string previousStructure)
    {
        var reportPath = Path.Combine(dir, "report.json");
        var task = new GeneralDataValidationV01Task(
            new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance),
            [new SchemaVerificationStrategyV1()], NullLogger<GeneralDataValidationV01Task>.Instance);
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
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["currentStructureFullFilename"]  = currentStructure,
                ["previousStructureFullFilename"] = previousStructure,
                ["deviationThreshold"]            = "0.25",
            }
        };

        var result = await task.ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
    }

    private static async Task InScenario(Func<string, string, string, string, string, string, Task> body)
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
            ReshapePrevious(previous);

            var currentStructure  = Path.Combine(dir, "gd-v01.json");
            var previousStructure = Path.Combine(dir, "gd-v01-previous.json");
            await File.WriteAllTextAsync(currentStructure, GdV01BaselineFactory.SyntheticStructureJson);
            await File.WriteAllTextAsync(previousStructure, PreviousStructureJson());

            await body(dir, current, template, previous, currentStructure, previousStructure);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public Task PreviousReadWithItsOwnStructure_OnlyTheCrossYearDeviationIsReported() =>
        InScenario(async (dir, current, template, previous, currentStructure, previousStructure) =>
        {
            var report = await Run(dir, current, template, previous, currentStructure, previousStructure);

            report.Halted.Should().BeNull();
            GdV01Assert.Exactly(report.Findings,
                new GdV01ExpectedFinding(
                    ValidationCheck.Deviation, FindingEvaluation.Information, "H11", "The value in cell H11 (2) indicates a significant relative change compared to the previous value (4)."));
        });

    // Control: the same previous workbook checked against the CURRENT structure file only. The changed
    // header fails the structure gate, and the shifted G-ST section is not read, so the deviation is
    // missed — the flaw the separate previous structure file removes.
    [Fact]
    public Task PreviousReadWithTheCurrentStructure_FailsTheGateAndMissesTheDeviation() =>
        InScenario(async (dir, current, template, previous, currentStructure, _) =>
        {
            var report = await Run(dir, current, template, previous, currentStructure, currentStructure);

            report.Findings.Should().ContainSingle(f =>
                f.Check == ValidationCheck.Structure &&
                f.Evaluation == FindingEvaluation.Fatal &&
                f.CheckResult.StartsWith("structure.unexpected-worksheet-structure"));
            // The finding names the workbook that failed — the previous response, not the current one.
            report.Findings.Single(f => f.Check == ValidationCheck.Structure).CheckResult
                .Should().Contain("worksheet 'General Data' in workbook 'previous.xlsx' does not match");
            report.Findings.Should().NotContain(f => f.Check == ValidationCheck.Deviation);
        });
}
