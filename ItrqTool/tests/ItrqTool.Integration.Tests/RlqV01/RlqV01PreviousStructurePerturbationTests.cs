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

namespace ItrqTool.Integration.Tests.RlqV01;

/// <summary>
/// Exact-set proof that RLQ v01 validation reads the previous response with its OWN structure file
/// (<c>previousStructureFullFilename</c>), through the real task, reader and structure gate.
/// <para>
/// The previous year's v01 template differs from the current one in geometry only: one row is
/// inserted above "Section Two" (header 12 → 13, question x4 row 13 → 14) and the xrefId column's
/// row-2 header text changed. The previous x4 answer is 6 against the current 4 (|4 − 6| / 6 ≥ 0.25),
/// so a correctly read previous response yields exactly one cross-year deviation at H13.
/// </para>
/// </summary>
public sealed class RlqV01PreviousStructurePerturbationTests
{
    private const string HeaderSuffix = " (2024)";

    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-rlqv01-previous-structure", Guid.NewGuid().ToString("N"));

    private static string XrefIdHeader() =>
        JsonNode.Parse(RlqV01BaselineFactory.SyntheticStructureJson)!["columns"]!["xrefId"]!["header"]!.GetValue<string>();

    /// <summary>The synthetic v01 structure with "Section Two" one row lower and the changed xrefId header.</summary>
    private static string PreviousStructureJson()
    {
        var root = JsonNode.Parse(RlqV01BaselineFactory.SyntheticStructureJson)!.AsObject();
        var two = root["sections"]!.AsArray()[1]!.AsObject();
        two["expectedName"]!.GetValue<string>().Should().Be("Section Two");
        two["headerRow"]    = 13;
        two["firstDataRow"] = 14;
        two["lastDataRow"]  = 14;
        root["columns"]!["xrefId"]!["header"] = XrefIdHeader() + HeaderSuffix;
        return root.ToJsonString();
    }

    /// <summary>Shifts "Section Two" one row down, changes the xrefId header and sets x4's answer to 6.</summary>
    private static void ReshapePrevious(string previousPath)
    {
        using var wb = new XLWorkbook(previousPath);
        var ws = wb.Worksheets.First();
        ws.Cell(13, "Q").GetString().Should().Be("x4");
        ws.Row(11).InsertRowsBelow(1);
        ws.Cell(2, "Q").Value = XrefIdHeader() + HeaderSuffix;
        ws.Cell(14, "H").Value = 6;
        wb.Save();
    }

    private static async Task<ValidationReport> Run(
        string dir, string current, string template, string previous,
        string currentStructure, string previousStructure)
    {
        var reportPath = Path.Combine(dir, "report.json");
        var task = new RiskLevelQuestionValidationV01Task(
            new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance),
            [new SchemaVerificationStrategyV1()], NullLogger<RiskLevelQuestionValidationV01Task>.Instance);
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
            Parameters = RlqV01BaselineFactory.TaskParameters(currentStructure, previousStructure),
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
            RlqV01BaselineFactory.WriteCurrent(current);
            RlqV01BaselineFactory.WriteTemplate(template);
            RlqV01BaselineFactory.WritePrevious(previous);
            ReshapePrevious(previous);

            var currentStructure  = Path.Combine(dir, "rlq-v01.json");
            var previousStructure = Path.Combine(dir, "rlq-v01-previous.json");
            await File.WriteAllTextAsync(currentStructure, RlqV01BaselineFactory.SyntheticStructureJson);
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
            report.Findings.Should().ContainSingle().Which.Should().Match<ValidationFinding>(f =>
                f.Check == ValidationCheck.Deviation &&
                f.Evaluation == FindingEvaluation.Information &&
                f.CellAddresses == "H13");
        });

    // Control: the same previous workbook checked against the CURRENT structure file only. The changed
    // header fails the structure gate, and the shifted section's header stops the run: only these findings are
    // reported.
    [Fact]
    public Task PreviousReadWithTheCurrentStructure_StopsAtTheHeaders() =>
        InScenario(async (dir, current, template, previous, currentStructure, _) =>
        {
            var report = await Run(dir, current, template, previous, currentStructure, currentStructure);

            report.Halted.Should().BeTrue();
            report.Findings.Should().HaveCount(2)
                .And.OnlyContain(f => f.Check == ValidationCheck.Structure && f.Evaluation == FindingEvaluation.Fatal);
            report.Findings[0].CheckResult.Should().StartWith("structure.unexpected-worksheet-structure")
                .And.Contain("in workbook 'previous.xlsx' does not match");
            report.Findings[1].CheckResult.Should().StartWith("Section header in the previous response at D");
        });
}
