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
using ItrqTool.Tasks.InformationSharingAgreementsValidation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.IsaV01;

/// <summary>
/// Builds ISA v01 workbooks laid out exactly as a structure file describes them — by default the
/// PRODUCTION file <c>configs/isa-v01.json</c> (the v01 layout: title B2, table headers B3:E3,
/// agreement rows 4–535) — and runs the real task over them (real reader, real gate).
/// <para>
/// Every workbook carries the template's data validation: Date &gt; 1 on C{first}:D1000 (the 2025 DV
/// runs past the table's last row). The template's table is empty. The clean current response lists
/// <see cref="Current"/> in rows 4–6 (CERT-EU ceased in 2025); the clean previous response lists
/// <see cref="Previous"/> (Europol EC3 ceased in 2024, so it need not be listed again).
/// </para>
/// </summary>
public static class IsaV01Fixture
{
    public const string Sheet = "Information sharing agreements";
    private const int DvLastRow = 1000;

    public static readonly (string Name, DateTime Validated, DateTime? Ceased, string Scope)[] Current =
    [
        ("FS-ISAC", new DateTime(2019, 3, 1), null, "Cyber threat intelligence"),
        ("CERT-EU", new DateTime(2021, 6, 15), new DateTime(2025, 9, 30), "Incident notifications"),
        ("ENISA", new DateTime(2024, 1, 10), null, "Vulnerability information"),
    ];

    public static readonly (string Name, DateTime Validated, DateTime? Ceased, string Scope)[] Previous =
    [
        ("FS-ISAC", new DateTime(2019, 3, 1), null, "Cyber threat intelligence"),
        ("CERT-EU", new DateTime(2021, 6, 15), null, "Incident notifications"),
        ("Europol EC3", new DateTime(2020, 2, 1), new DateTime(2024, 11, 30), "Cybercrime trends"),
    ];

    public enum Kind { Current, Template, Previous }

    public static string ProductionStructureJson() =>
        File.ReadAllText(Path.Combine(SolutionRoot(), "configs", "isa-v01.json"));

    /// <summary>The production structure edited in place.</summary>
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
        var s = IsaStructureLoader.Load(structureJson ?? ProductionStructureJson(), "v01");
        var t = s.Table!;
        var c = t.Columns!;

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(s.SheetName!);
        foreach (var col in s.ToWorksheetSchema().Columns)
            ws.Cell($"{col.Column}{col.Row ?? t.HeaderRow}").Value = col.CanonicalHeader;

        int first = t.FirstRow!.Value, last = t.LastRow!.Value;
        ws.Range($"{c.ValidationDate!.Column}{first}:{c.ValidationDate.Column}{Math.Max(last, DvLastRow)}")
            .CreateDataValidation().Date.GreaterThan(DateTime.FromOADate(1));
        ws.Range($"{c.CessationDate!.Column}{first}:{c.CessationDate.Column}{Math.Max(last, DvLastRow)}")
            .CreateDataValidation().Date.GreaterThan(DateTime.FromOADate(1));

        var rows = kind switch { Kind.Current => Current, Kind.Previous => Previous, _ => [] };
        for (var n = 0; n < rows.Length; n++)
        {
            var row = first + n;
            ws.Cell($"{c.Name!.Column}{row}").Value = rows[n].Name;
            ws.Cell($"{c.ValidationDate.Column}{row}").Value = rows[n].Validated;
            if (rows[n].Ceased is { } ceased)
                ws.Cell($"{c.CessationDate.Column}{row}").Value = ceased;
            ws.Cell($"{c.Scope!.Column}{row}").Value = rows[n].Scope;
        }

        edit?.Invoke(ws);
        wb.SaveAs(path);
    }

    /// <summary>Runs the task over the three workbooks; the structure json files are written first.</summary>
    public static async Task<ValidationReport> Run(
        string dir, string current, string template, string previous,
        string? currentStructureJson = null, string? previousStructureJson = null,
        Dictionary<string, string>? extraParameters = null)
    {
        var currentStructure = Path.Combine(dir, "isa-v01.json");
        var previousStructure = Path.Combine(dir, "isa-v01-previous.json");
        await File.WriteAllTextAsync(currentStructure, currentStructureJson ?? ProductionStructureJson());
        await File.WriteAllTextAsync(previousStructure, previousStructureJson ?? ProductionStructureJson());

        var parameters = new Dictionary<string, string>(extraParameters ?? [], StringComparer.OrdinalIgnoreCase)
        {
            ["currentStructureFullFilename"] = currentStructure,
            ["previousStructureFullFilename"] = previousStructure,
        };
        var reportPath = Path.Combine(dir, "report.json");
        var task = new InformationSharingAgreementsValidationV01Task(
            new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance),
            [new SchemaVerificationStrategyV1()], NullLogger<InformationSharingAgreementsValidationV01Task>.Instance);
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
public sealed record IsaExpectedFinding(
    ValidationCheck Check, FindingEvaluation Evaluation, string CellAddresses, string CheckResultSubstring);

public static class IsaAssert
{
    public static void Exactly(IReadOnlyList<ValidationFinding> actual, params IsaExpectedFinding[] expected)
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
