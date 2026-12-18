using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.InformationSharingAgreementsValidation;
using ItrqTool.Tasks.QuestionnaireValidation;

namespace ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation;

/// <summary>
/// Small in-memory ISA fixtures shared by the ISA unit tests: a structure with a four-row table
/// (rows 4–7; B name, C validation date, D cessation date, E scope), cell builders and row builders
/// shaped like IsaReader's output.
/// </summary>
internal static class IsaTestData
{
    public const string Sheet = "Information sharing agreements";

    public static string Col(string role, string letter) => $$"""
      "{{role}}":{"column":"{{letter}}","header":"{{role}} header"}
    """;

    public static string TableColumns(string name = "B", string validation = "C", string cessation = "D", string scope = "E") =>
        string.Join(",", Col("name", name), Col("validationDate", validation), Col("cessationDate", cessation),
            Col("scope", scope));

    /// <summary>A valid structure file; every part can be replaced for a rejection test.</summary>
    public static string StructureJson(
        string version = "v01", string questionnaire = "isa", string? columns = null,
        int headerRow = 3, int firstRow = 4, int lastRow = 7, string title = """{"column":"B","row":2,"text":"Title"}""") => $$"""
    {
      "questionnaire":"{{questionnaire}}","version":"{{version}}","formatVersion":1,
      "sheetName":"{{Sheet}}",
      "title":{{title}},
      "table":{ "headerRow":{{headerRow}},"firstRow":{{firstRow}},"lastRow":{{lastRow}},
                "columns":{ {{columns ?? TableColumns()}} } }
    }
    """;

    public static IsaStructure Structure(string? json = null) => IsaStructureLoader.Load(json ?? StructureJson(), "v01");

    // ── ExcelCellStructure (reader input) ──
    public static ExcelCellStructure Text(string text, object? native = null) =>
        new(text, null, null, null, NativeValue: native ?? text);
    public static ExcelCellStructure DateDv(DateTime? date = null) =>
        new(date?.ToString("yyyy-MM-dd") ?? "", "Date", "1", null, DataValidationOperator: "GreaterThan", NativeValue: date);
    public static ExcelCellStructure ListCell(string text, string formula) =>
        new(text, "List", formula, null, NativeValue: text);

    // ── IsaCell / IsaRow (aligner + check input) ──
    public static IsaCell Cell(string col, int row, string? text = null, object? native = null,
        string? dvType = null, string? dvOp = null, string? dvFormula = null) => new()
    {
        Column = col, Row = row, Text = text, NativeValue = native ?? text,
        DvType = dvType, DvOperator = dvOp, DvFormula = dvFormula,
    };

    /// <summary>A date cell carrying the template's Date DV (&gt; 1); blank when <paramref name="date"/> is null.</summary>
    public static IsaCell DateCell(string col, int row, DateTime? date) =>
        date is null
            ? Cell(col, row, dvType: "Date", dvOp: "GreaterThan", dvFormula: "1")
            : Cell(col, row, date.Value.ToString("yyyy-MM-dd"), date.Value, "Date", "GreaterThan", "1");

    public static IsaRow Row(int row, string? name = null, IsaCell? validation = null, IsaCell? cessation = null,
        string? scope = null)
    {
        var cells = new[]
        {
            Cell("B", row, name),
            validation ?? DateCell("C", row, null),
            cessation ?? DateCell("D", row, null),
            Cell("E", row, scope),
        };
        return new IsaRow
        {
            RowNumber = row, Key = $"row-{row}", Text = "name header",
            IsUsed = cells.Any(c => c.Text is not null),
            Cells = cells.ToDictionary(c => c.Column),
        };
    }

    /// <summary>A filled agreement row; no cessation date unless given.</summary>
    public static IsaRow Filled(int row, string name, DateTime? ceased = null) =>
        Row(row, name, DateCell("C", row, new DateTime(2023, 1, row)), DateCell("D", row, ceased), $"Scope of {name}");

    /// <summary>The empty template: four empty rows with the Date DV on C and D.</summary>
    public static List<IsaRow> TemplateRows() => Enumerable.Range(4, 4).Select(r => Row(r)).ToList();

    /// <summary>A clean response: two agreements in rows 4–5, the second ceased in 2025.</summary>
    public static List<IsaRow> CleanRows() =>
        [Filled(4, "FS-ISAC"), Filled(5, "CERT-EU", new DateTime(2025, 6, 30)), Row(6), Row(7)];

    /// <summary>Runs the ISA v01 profile over current vs template rows (no overrides).</summary>
    public static IReadOnlyList<ValidationFinding> Run(
        IReadOnlyList<IsaRow> current, IReadOnlyList<IsaRow>? template = null,
        IReadOnlyDictionary<string, FindingEvaluation>? overrides = null) =>
        ValidationPipeline.RunFromAlignedGated(
            IsaAligner.Align(current, template ?? TemplateRows()),
            IsaV01Profile.Build(Structure()),
            overrides ?? new Dictionary<string, FindingEvaluation>(),
            new List<TaskMessage>(), CancellationToken.None).Findings;

    /// <summary>Replaces the row with the same key.</summary>
    public static List<IsaRow> With(this List<IsaRow> rows, params IsaRow[] replacements)
    {
        var list = rows.ToList();
        foreach (var r in replacements)
            list[list.FindIndex(x => x.Key == r.Key)] = r;
        return list;
    }
}
