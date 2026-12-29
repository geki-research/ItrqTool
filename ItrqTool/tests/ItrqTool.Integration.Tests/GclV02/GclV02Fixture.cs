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

namespace ItrqTool.Integration.Tests.GclV02;

/// <summary>
/// Builds GCL v02 workbooks laid out exactly as a structure file describes them — by default the
/// PRODUCTION file <c>configs/gcl-v02.json</c> (the v02 layout: title B2, field labels B3–B6,
/// totals label D7 with the totals at E7/F7, table headers B9:I9, rows 10–1090 numbered 1..1081) — and runs
/// the real task over them (real reader, real gate).
/// <para>
/// Both workbooks carry the template's data validation: C4 List <c>"Calendar year, Accounting year"</c>,
/// C5 List <see cref="PeriodList"/> (the list Excel enforces, as in 2025), C10:C1090 Date &gt; 1. The
/// template holds the placeholders in C3–C5 and at the totals cells. The clean response (zero findings)
/// fills the fields and three incidents in rows 10–12 (<see cref="Incidents"/>; rows 10 and 11 are one
/// incident for two affected entities) with matching totals (E7 160.75, F7 25).
/// </para>
/// </summary>
public static class GclV02Fixture
{
    public const string Sheet = "Gross costs and losses";
    public const string PeriodList =
        "\"Jan-Dec,Feb-Jan,Mar-Feb,Apr-Mar,May-Apr,Jun-May,Jul-Jun,Auf-Jul,Sep-Aug,Oct-Sep,Nov-Oct,Dec-Nov\"";

    // Synthetic, well-formed LEIs (ISO 17442 check digits valid).
    public const string Lei1 = "TESTLEI0000000000135";
    public const string Lei2 = "TESTLEI0000000000232";
    public const string Lei3 = "TESTLEI0000000000329";

    public static readonly (string FeRef, string CaRef, double Gross, double Recoveries, string Lei)[] Incidents =
    [
        ("INC-2025-001", "CA-2025-0101", 120.5, 20, Lei1),
        ("INC-2025-001", "CA-2025-0101", 30.25, 0, Lei2),
        ("INC-2025-002", "CA-2025-0102", 10, 5, Lei3),
    ];
    public const double GrossTotal = 160.75;
    public const double RecoveriesTotal = 25;

    public enum Kind { Current, Template }

    public static string ProductionStructureJson() =>
        File.ReadAllText(Path.Combine(SolutionRoot(), "configs", "gcl-v02.json"));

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
        var s = GclStructureLoader.Load(structureJson ?? ProductionStructureJson(), "v02");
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

        var (grossTotalCol, grossTotalRow) = s.TotalsGrossCell();
        var (recovTotalCol, recovTotalRow) = s.TotalsRecoveriesCell();
        if (kind == Kind.Template)
        {
            ws.Cell($"{v}{f.ReferenceYear!.Row}").Value = "< Reference year >";
            ws.Cell($"{v}{f.YearType.Row}").Value = "< Accounting year/Calendar year >";
            ws.Cell($"{v}{f.ReferencePeriod.Row}").Value = "< Reference period >";
            ws.Cell($"{grossTotalCol}{grossTotalRow}").Value = "< Total gross costs and losses > ";
            ws.Cell($"{recovTotalCol}{recovTotalRow}").Value = "< Total recoveries > ";
        }
        else
        {
            ws.Cell($"{v}{f.ReferenceYear!.Row}").Value = 2025;
            ws.Cell($"{v}{f.YearType.Row}").Value = "Accounting year";
            ws.Cell($"{v}{f.ReferencePeriod.Row}").Value = "Jul-Jun";
            ws.Cell($"{grossTotalCol}{grossTotalRow}").Value = GrossTotal;
            ws.Cell($"{recovTotalCol}{recovTotalRow}").Value = RecoveriesTotal;
            for (var n = 0; n < Incidents.Length; n++)
            {
                var row = first + n;
                var i = Incidents[n];
                ws.Cell($"{c.SubmissionDate.Column}{row}").Value = new DateTime(2025, 9, 10 + n);
                ws.Cell($"{c.FeIncidentReference!.Column}{row}").Value = i.FeRef;
                ws.Cell($"{c.CaIncidentReference!.Column}{row}").Value = i.CaRef;
                ws.Cell($"{c.GrossCosts!.Column}{row}").Value = i.Gross;
                ws.Cell($"{c.Recoveries!.Column}{row}").Value = i.Recoveries;
                ws.Cell($"{c.SubmittingEntityCode!.Column}{row}").Value = Lei1;
                ws.Cell($"{c.AffectedEntityLei!.Column}{row}").Value = i.Lei;
            }
        }

        edit?.Invoke(ws);
        wb.SaveAs(path);
    }

    /// <summary>Runs the v02 task over the two workbooks; the structure json is written to a file first.</summary>
    public static async Task<ValidationReport> Run(
        string dir, string current, string template, string? structureJson = null,
        Dictionary<string, string>? extraParameters = null)
    {
        var structure = Path.Combine(dir, "gcl-v02.json");
        await File.WriteAllTextAsync(structure, structureJson ?? ProductionStructureJson());

        var parameters = new Dictionary<string, string>(extraParameters ?? [], StringComparer.OrdinalIgnoreCase)
        {
            ["structureFullFilename"] = structure,
        };
        var reportPath = Path.Combine(dir, "report.json");
        var task = new GrossCostsLossesValidationV02Task(
            new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance),
            [new SchemaVerificationStrategyV1()], NullLogger<GrossCostsLossesValidationV02Task>.Instance);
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
