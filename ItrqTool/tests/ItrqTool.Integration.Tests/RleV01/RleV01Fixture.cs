using System.IO;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.ValidationTasks;
using ItrqTool.Tasks;
using ItrqTool.Tasks.RiskLevelExposureValidation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.RleV01;

/// <summary>
/// Builds RLE v01 workbooks laid out exactly as a structure file describes them — by default the
/// PRODUCTION file <c>configs/rle-v01.json</c> (the v01 layout: four domains on rows 3/5/7/9, answers
/// on 4/6/8/10, row-2 headers verbatim) — and runs the real task over them (real reader, real gate).
/// <para>
/// Clean trio (zero findings): the current response answers G = 2/3/2/1 with an explanation in H and
/// provided-by in K, last year's values in E/F; the previous response has the same G answers; the
/// template has the domains and blank inputs. G and E carry the template's List DV <c>"1,2,3,4"</c>.
/// </para>
/// </summary>
public static class RleV01Fixture
{
    public const string Sheet = "IT Risk Level Assessment";
    public static readonly int[] CleanAnswers = [2, 3, 2, 1];

    public enum Kind { Current, Template, Previous }

    public static string ProductionStructureJson() =>
        File.ReadAllText(Path.Combine(SolutionRoot(), "configs", "rle-v01.json"));

    /// <summary>The production structure edited in place (headers, domains) for a previous year.</summary>
    public static string EditedStructureJson(Action<JsonObject> edit)
    {
        var root = JsonNode.Parse(ProductionStructureJson())!.AsObject();
        edit(root);
        return root.ToJsonString();
    }

    /// <summary>
    /// Writes a workbook of <paramref name="kind"/> laid out by <paramref name="structureJson"/>
    /// (default: production), then applies <paramref name="edit"/> to the sheet.
    /// </summary>
    public static void Write(string path, Kind kind, string? structureJson = null, Action<IXLWorksheet>? edit = null)
    {
        var structure = RleStructureLoader.Load(structureJson ?? ProductionStructureJson(), "v01");
        var c = structure.Columns!;

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(structure.SheetName!);
        foreach (var col in structure.ToWorksheetSchema().Columns)
            ws.Cell($"{col.Column}{structure.HeaderRow}").Value = col.CanonicalHeader;

        var domains = structure.DomainList;
        for (var n = 0; n < domains.Count; n++)
        {
            var d = domains[n];
            var r = d.AnswerRow;
            ws.Cell($"{c.Domain!.Column}{d.Row}").Value = d.Name;
            var answer = CleanAnswers[n % CleanAnswers.Length];
            switch (kind)
            {
                case Kind.Current:
                    ws.Cell($"{c.PreviousAnswer!.Column}{r}").Value = answer;
                    ws.Cell($"{c.PreviousExplanation!.Column}{r}").Value = $"last year {d.Name}";
                    ws.Cell($"{c.Answer!.Column}{r}").Value = answer;
                    ws.Cell($"{c.Explanation!.Column}{r}").Value = $"this year {d.Name}";
                    ws.Cell($"{c.ProvidedBy!.Column}{r}").Value = "Unit-A";
                    break;
                case Kind.Previous:
                    ws.Cell($"{c.Answer!.Column}{r}").Value = answer;
                    ws.Cell($"{c.Explanation!.Column}{r}").Value = $"last year {d.Name}";
                    ws.Cell($"{c.ProvidedBy!.Column}{r}").Value = "Unit-A";
                    break;
            }
            foreach (var dvCol in new[] { c.PreviousAnswer!.Column!, c.Answer!.Column! })
                ws.Cell($"{dvCol}{r}").CreateDataValidation().List("\"1,2,3,4\"");
        }

        edit?.Invoke(ws);
        wb.SaveAs(path);
    }

    /// <summary>Runs the task over the three workbooks; each structure json is written to a file first.</summary>
    public static async Task<ValidationReport> Run(
        string dir, string current, string template, string previous,
        string? currentStructureJson = null, string? previousStructureJson = null,
        Dictionary<string, string>? extraParameters = null)
    {
        var currentStructure  = Path.Combine(dir, "rle-v01.json");
        var previousStructure = Path.Combine(dir, "rle-v01-previous.json");
        await File.WriteAllTextAsync(currentStructure,  currentStructureJson ?? ProductionStructureJson());
        await File.WriteAllTextAsync(previousStructure, previousStructureJson ?? currentStructureJson ?? ProductionStructureJson());

        var parameters = new Dictionary<string, string>(extraParameters ?? [], StringComparer.OrdinalIgnoreCase)
        {
            ["currentStructureFullFilename"]  = currentStructure,
            ["previousStructureFullFilename"] = previousStructure,
        };
        var reportPath = Path.Combine(dir, "report.json");
        var task = new RiskLevelExposureValidationV01Task(
            new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance),
            [new SchemaVerificationStrategyV1()], NullLogger<RiskLevelExposureValidationV01Task>.Instance);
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
            Parameters = parameters
        };

        var result = await TaskProbe.Run(task, ctx);

        result.Succeeded.Should().BeTrue(string.Join(" | ", result.Messages.Select(m => m.Text)));
        return ValidationReportSerializer.Deserialize(await File.ReadAllTextAsync(reportPath));
    }

    public static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }
}

/// <summary>One expected finding of an exact-set assertion.</summary>
public sealed record RleExpectedFinding(
    ValidationCheck Check, FindingEvaluation Evaluation, string CellAddresses, string CheckResultSubstring);

public static class RleAssert
{
    public static void Exactly(IReadOnlyList<ValidationFinding> actual, params RleExpectedFinding[] expected)
    {
        var dump = string.Join("; ", actual.Select(f => $"{f.Check}/{f.Evaluation}/{f.CellAddresses}: {f.CheckResult}"));
        actual.Should().HaveCount(expected.Length, "expected {0} finding(s); actual: [{1}]", expected.Length, dump);
        foreach (var ex in expected)
            actual.Should().Contain(f =>
                f.Check == ex.Check && f.Evaluation == ex.Evaluation && f.CellAddresses == ex.CellAddresses &&
                f.CheckResult.Contains(ex.CheckResultSubstring),
                "expected {0}/{1}/{2} containing '{3}'; actual: [{4}]",
                ex.Check, ex.Evaluation, ex.CellAddresses, ex.CheckResultSubstring, dump);
    }
}
