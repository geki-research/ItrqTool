using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

/// <summary>
/// Small in-memory GCL fixtures shared by the GCL unit tests: a structure with a four-row table
/// (rows 10–13), cell builders and row builders shaped like GclReader's output.
/// </summary>
internal static class GclTestData
{
    public const string Sheet = "Gross costs and losses";
    public const string YearTypeList = "\"Calendar year, Accounting year\"";
    public const string PeriodList = "\"Jan-Dec,Feb-Jan,Dec-Nov\"";

    public static string Col(string role, string letter) => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header"}
    """;

    public static string TableColumns(string date = "C") =>
        string.Join(",", Col("number", "B"), Col("submissionDate", date), Col("incidentReference", "D"),
            Col("grossCosts", "E"), Col("recoveries", "F"));

    public static string Fields(string? comments = null) => $$"""
      "labelColumn":"B","valueColumn":"C",
      "referenceYear":{"row":3,"label":"Reference year"},
      "yearType":{"row":4,"label":"Year type"},
      "referencePeriod":{"row":5,"label":"Reference period"},
      {{comments ?? "\"comments\":{\"row\":6,\"label\":\"Comments\"}"}}
    """;

    /// <summary>A valid structure file; every part can be replaced for a rejection test.</summary>
    public static string StructureJson(
        string version = "v01", string questionnaire = "gcl", string? fields = null, string? columns = null,
        string totals = """{"row":7,"labelColumn":"D","label":"Total"}""",
        int headerRow = 9, int firstRow = 10, int lastRow = 13, string title = """{"column":"B","row":2,"text":"Title"}""") => $$"""
    {
      "questionnaire":"{{questionnaire}}","version":"{{version}}","formatVersion":1,
      "sheetName":"{{Sheet}}",
      "title":{{title}},
      "fields":{ {{fields ?? Fields()}} },
      "totals":{{totals}},
      "table":{ "headerRow":{{headerRow}},"firstRow":{{firstRow}},"lastRow":{{lastRow}},
                "columns":{ {{columns ?? TableColumns()}} } }
    }
    """;

    public static GclStructure Structure() => GclStructureLoader.Load(StructureJson(), "v01");

    // ── ExcelCellStructure (reader input) ──
    public static ExcelCellStructure Text(string text, object? native = null) =>
        new(text, null, null, null, NativeValue: native ?? text);
    public static ExcelCellStructure Number(double value) =>
        new(value.ToString(System.Globalization.CultureInfo.InvariantCulture), null, null, null, NativeValue: value);
    public static ExcelCellStructure ListCell(string text, string formula) =>
        new(text, "List", formula, null, NativeValue: text);

    // ── GclCell / GclRow (aligner + check input) ──
    public static GclCell Cell(string col, int row, string? text = null, object? native = null,
        string? dvType = null, string? dvOp = null, string? dvFormula = null, IReadOnlyList<string>? list = null) => new()
    {
        Column = col, Row = row, Text = text, NativeValue = native ?? text,
        DvType = dvType, DvOperator = dvOp, DvFormula = dvFormula, DvListValues = list,
    };

    public static GclCell Amount(string col, int row, double? value) =>
        value is null ? Cell(col, row) : Cell(col, row, value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), value.Value);

    public static GclCell DateCell(int row, DateTime? date) =>
        date is null
            ? Cell("C", row, dvType: "Date", dvOp: "GreaterThan", dvFormula: "1")
            : Cell("C", row, date.Value.ToString("yyyy-MM-dd"), date.Value, "Date", "GreaterThan", "1");

    public static GclRow Field(string role, int row, string label, GclCell value) => new()
    {
        Kind = GclRowKind.Field, Role = role, RowNumber = row, Key = $"C{row}", Text = label,
        Cells = new Dictionary<string, GclCell> { ["C"] = value },
    };

    /// <summary>The three checked fields; values null → blank (template), else the given texts.</summary>
    public static IEnumerable<GclRow> Fields(string? year, string? type, string? period,
        string yearTypeList = YearTypeList, string periodList = PeriodList)
    {
        yield return Field("referenceYear", 3, "Reference year", Cell("C", 3, year));
        yield return Field("yearType", 4, "Year type",
            Cell("C", 4, type, dvType: "List", dvFormula: yearTypeList, list: ["Calendar year", "Accounting year"]));
        yield return Field("referencePeriod", 5, "Reference period",
            Cell("C", 5, period, dvType: "List", dvFormula: periodList, list: ["Jan-Dec", "Feb-Jan", "Dec-Nov"]));
    }

    public static GclRow TotalsOf(GclCell gross, GclCell recoveries) => new()
    {
        Kind = GclRowKind.Totals, Role = "totals", RowNumber = 7, Key = "totals", Text = "Total",
        Cells = new Dictionary<string, GclCell> { ["E"] = gross, ["F"] = recoveries },
    };

    public static GclRow Totals(double? gross, double? recoveries) =>
        TotalsOf(Amount("E", 7, gross), Amount("F", 7, recoveries));

    public static GclRow Incident(int row, string? number = null, GclCell? date = null, string? reference = null,
        GclCell? gross = null, GclCell? recoveries = null)
    {
        var cells = new[]
        {
            Cell("B", row, number ?? (row - 9).ToString()),
            date ?? DateCell(row, null),
            Cell("D", row, reference),
            gross ?? Cell("E", row),
            recoveries ?? Cell("F", row),
        };
        return new GclRow
        {
            Kind = GclRowKind.Incident, Role = "incident", RowNumber = row, Key = $"row-{row}",
            Text = "number header", Number = cells[0].Text,
            IsUsed = cells.Skip(1).Any(c => c.Text is not null),
            Cells = cells.ToDictionary(c => c.Column),
        };
    }

    /// <summary>A filled incident row: date, reference, gross costs, recoveries.</summary>
    public static GclRow Filled(int row, string reference, double gross, double recoveries) =>
        Incident(row, date: DateCell(row, new DateTime(2025, 3, row)), reference: reference,
            gross: Amount("E", row, gross), recoveries: Amount("F", row, recoveries));

    /// <summary>The empty template: blank fields and totals, four empty numbered rows.</summary>
    public static List<GclRow> TemplateRows() =>
        [.. Fields(null, null, null), Totals(null, null), .. Enumerable.Range(10, 4).Select(r => Incident(r))];

    /// <summary>A clean response: fields filled, two incidents in rows 10–11, matching totals.</summary>
    public static List<GclRow> CleanRows() =>
    [
        .. Fields("2025", "Calendar year", "Jan-Dec"),
        Totals(15.5, 2),
        Filled(10, "INC-1", 10.25, 2), Filled(11, "INC-2", 5.25, 0),
        Incident(12), Incident(13),
    ];

    /// <summary>Runs the GCL v01 profile over current vs template rows (no overrides).</summary>
    public static IReadOnlyList<ValidationFinding> Run(
        IReadOnlyList<GclRow> current, IReadOnlyList<GclRow>? template = null,
        IReadOnlyDictionary<string, FindingEvaluation>? overrides = null) =>
        ValidationPipeline.RunFromAlignedGated(
            GclAligner.Align(current, template ?? TemplateRows()),
            GclV01Profile.Build(Structure()),
            overrides ?? new Dictionary<string, FindingEvaluation>(),
            new List<TaskMessage>(), CancellationToken.None).Findings;

    /// <summary>Replaces the row with the same key.</summary>
    public static List<GclRow> With(this List<GclRow> rows, params GclRow[] replacements)
    {
        var list = rows.ToList();
        foreach (var r in replacements)
            list[list.FindIndex(x => x.Key == r.Key)] = r;
        return list;
    }
}
