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
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.Validation;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.GclV01;

/// <summary>
/// Builds GCL v01 workbooks laid out exactly as a structure file describes them — by default the
/// PRODUCTION file <c>configs/gcl-v01.json</c> (the v01 layout: title B2, field labels B3–B6, totals
/// label D7, table headers B9:F9, rows 10–1090 numbered 1..1081) — and runs the real task over them
/// (real reader, real gate).
/// <para>
/// Both workbooks carry the template's data validation: C4 List <c>"Calendar year, Accounting year"</c>,
/// C5 List <see cref="PeriodList"/> (the list Excel enforces on the auditor template), C10:C1090 Date &gt; 1.
/// The template holds the 2025 placeholders in C3–C5 and E7/F7. The clean response (zero findings) fills
/// the fields (2025 / Calendar year / Jan-Dec) and three incidents in rows 10–12 (<see cref="Incidents"/>)
/// with matching totals (E7 160.75, F7 25).
/// </para>
/// </summary>
public static class GclV01Fixture
{
    public const string Sheet = "Gross costs and losses";
    public const string PeriodList =
        "\"Jan-Dec,Feb-Jan,Mar-Feb,Apr-Mar,May-Apr,Jun-May,Jul-Jun,Auf-Jul,Sep-Aug,Oct-Sep,Nov-Oct,Dec-Nov\"";

    public static readonly (string Reference, double Gross, double Recoveries)[] Incidents =
        [("INC-2025-001", 120.5, 20), ("INC-2025-002", 30.25, 0), ("INC-2025-003", 10, 5)];
    public const double GrossTotal = 160.75;
    public const double RecoveriesTotal = 25;

    public enum Kind { Current, Template }

    public static string ProductionStructureJson() =>
        File.ReadAllText(Path.Combine(SolutionRoot(), "configs", "gcl-v01.json"));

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
        var s = GclStructureLoader.Load(structureJson ?? ProductionStructureJson(), "v01");
        var f = s.Fields!;
        var t = s.Table!;
        var c = t.Columns!;
        var v = f.ValueColumn!;

        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(s.SheetName!);
        foreach (var col in s.ToWorksheetSchema().Columns)
            ws.Cell($"{col.Column}{col.Row ?? t.HeaderRow}").Value = col.CanonicalHeader;
        foreach (var (_, spec) in f.Roles())
            ws.Cell($"{f.LabelColumn}{spec!.Row}").Value = spec.Label;
        ws.Cell($"{s.Totals!.LabelColumn}{s.Totals.Row}").Value = s.Totals.Label;

        int first = t.FirstRow!.Value, last = t.LastRow!.Value;
        for (var row = first; row <= last; row++)
            ws.Cell($"{c.Number!.Column}{row}").Value = row - first + 1;

        ws.Cell($"{v}{f.YearType!.Row}").CreateDataValidation().List("\"Calendar year, Accounting year\"");
        ws.Cell($"{v}{f.ReferencePeriod!.Row}").CreateDataValidation().List(PeriodList);
        ws.Range($"{c.SubmissionDate!.Column}{first}:{c.SubmissionDate.Column}{last}")
            .CreateDataValidation().Date.GreaterThan(DateTime.FromOADate(1));

        var totalsRow = s.Totals.Row!.Value;
        var gross = c.GrossCosts!.Column!;
        var recov = c.Recoveries!.Column!;
        if (kind == Kind.Template)
        {
            ws.Cell($"{v}{f.ReferenceYear!.Row}").Value = "< Reference year >";
            ws.Cell($"{v}{f.YearType.Row}").Value = "< Accounting year/Calendar year >";
            ws.Cell($"{v}{f.ReferencePeriod.Row}").Value = "< Reference period >";
            ws.Cell($"{gross}{totalsRow}").Value = "< Total gross costs and losses > ";
            ws.Cell($"{recov}{totalsRow}").Value = "< Total recoveries > ";
        }
        else
        {
            ws.Cell($"{v}{f.ReferenceYear!.Row}").Value = 2025;
            ws.Cell($"{v}{f.YearType.Row}").Value = "Calendar year";
            ws.Cell($"{v}{f.ReferencePeriod.Row}").Value = "Jan-Dec";
            ws.Cell($"{gross}{totalsRow}").Value = GrossTotal;
            ws.Cell($"{recov}{totalsRow}").Value = RecoveriesTotal;
            for (var n = 0; n < Incidents.Length; n++)
            {
                var row = first + n;
                ws.Cell($"{c.SubmissionDate.Column}{row}").Value = new DateTime(2025, 2, 10 + n);
                ws.Cell($"{c.IncidentReference!.Column}{row}").Value = Incidents[n].Reference;
                ws.Cell($"{gross}{row}").Value = Incidents[n].Gross;
                ws.Cell($"{recov}{row}").Value = Incidents[n].Recoveries;
            }
        }

        edit?.Invoke(ws);
        wb.SaveAs(path);
    }

    /// <summary>Runs the task over the two workbooks; the structure json is written to a file first.</summary>
    public static async Task<ValidationReport> Run(
        string dir, string current, string template, string? structureJson = null,
        Dictionary<string, string>? extraParameters = null)
    {
        var structure = Path.Combine(dir, "gcl-v01.json");
        await File.WriteAllTextAsync(structure, structureJson ?? ProductionStructureJson());

        var parameters = new Dictionary<string, string>(extraParameters ?? [], StringComparer.OrdinalIgnoreCase)
        {
            ["structureFullFilename"] = structure,
        };
        var reportPath = Path.Combine(dir, "report.json");
        var task = new GrossCostsLossesValidationV01Task(
            new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance),
            [new SchemaVerificationStrategyV1()], NullLogger<GrossCostsLossesValidationV01Task>.Instance);
        var ctx = new TaskExecutionContext(
            TaskId: "validate",
            InputPaths: new Dictionary<string, string> { ["currentResponse"] = current, ["emptyTemplate"] = template },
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
public sealed record GclExpectedFinding(
    ValidationCheck Check, FindingEvaluation Evaluation, string CellAddresses, string CheckResultSubstring);

public static class GclAssert
{
    public static void Exactly(IReadOnlyList<ValidationFinding> actual, params GclExpectedFinding[] expected)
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
