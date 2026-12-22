using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using ItrqTool.Tasks.QuestionnaireValidation;
using static ItrqTool.Tasks.Tests.GrossCostsLossesValidation.GclTestData;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

/// <summary>
/// Small in-memory GCL v02 fixtures: the v02 layout of the 2025H2-2026H1 template on a four-row table
/// (rows 10–13) — B number, C date, D financial entity's reference, E competent authority's reference,
/// F gross costs, G recoveries, H submitting entity's code, I affected entity's LEI; totals at E7 (gross
/// costs) and F7 (recoveries), i.e. NOT above their amount columns. Fields and cell builders come from
/// <see cref="GclTestData"/>.
/// </summary>
internal static class GclV02TestData
{
    // Synthetic, well-formed LEIs (ISO 17442 check digits valid).
    public const string Lei1 = "TESTLEI0000000000135";
    public const string Lei2 = "TESTLEI0000000000232";
    public const string Lei3 = "TESTLEI0000000000329";
    /// <summary>Lei1 with a wrong check digit.</summary>
    public const string BadChecksumLei = "TESTLEI0000000000136";

    public static string TableColumns(string feRef = "D") =>
        string.Join(",", Col("number", "B"), Col("submissionDate", "C"), Col("feIncidentReference", feRef),
            Col("caIncidentReference", "E"), Col("grossCosts", "F"), Col("recoveries", "G"),
            Col("submittingEntityCode", "H"), Col("affectedEntityLei", "I"));

    public const string Totals02 = """{"row":7,"labelColumn":"D","label":"Total","grossCostsCell":"E7","recoveriesCell":"F7"}""";

    public static string StructureJson(string? columns = null, string totals = Totals02, string version = "v02") =>
        GclTestData.StructureJson(version: version, columns: columns ?? TableColumns(), totals: totals);

    public static GclStructure Structure() => GclStructureLoader.Load(StructureJson(), "v02");

    // ── GclRow builders shaped like GclReader's v02 output ──
    public static GclRow Totals(double? gross, double? recoveries) =>
        TotalsOf(Amount("E", 7, gross), Amount("F", 7, recoveries));

    public static GclRow Incident(int row, string? number = null, GclCell? date = null,
        string? feRef = null, string? caRef = null, GclCell? gross = null, GclCell? recoveries = null,
        string? submitter = null, string? lei = null)
    {
        var cells = new[]
        {
            Cell("B", row, number ?? (row - 9).ToString()),
            date ?? DateCell(row, null),
            Cell("D", row, feRef),
            Cell("E", row, caRef),
            gross ?? Cell("F", row),
            recoveries ?? Cell("G", row),
            Cell("H", row, submitter),
            Cell("I", row, lei),
        };
        return new GclRow
        {
            Kind = GclRowKind.Incident, Role = "incident", RowNumber = row, Key = $"row-{row}",
            Text = "number header", Number = cells[0].Text,
            IsUsed = cells.Skip(1).Any(c => c.Text is not null),
            Cells = cells.ToDictionary(c => c.Column),
        };
    }

    /// <summary>A filled incident row: every data cell of the v02 table.</summary>
    public static GclRow Filled(int row, string feRef, string lei, double gross, double recoveries,
        string? caRef = null, string? submitter = null) =>
        Incident(row, date: DateCell(row, new DateTime(2025, 9, row)), feRef: feRef,
            caRef: caRef ?? $"CA-{feRef}", gross: Amount("F", row, gross), recoveries: Amount("G", row, recoveries),
            submitter: submitter ?? Lei1, lei: lei);

    /// <summary>The empty template: blank fields and totals, four empty numbered rows.</summary>
    public static List<GclRow> TemplateRows() =>
        [.. Fields(null, null, null), Totals(null, null), .. Enumerable.Range(10, 4).Select(r => Incident(r))];

    /// <summary>
    /// A clean response: fields filled, incidents in rows 10–12 (rows 10 and 11 are one incident for two
    /// affected entities), matching totals 17.5 / 3.
    /// </summary>
    public static List<GclRow> CleanRows() =>
    [
        .. Fields("2025", "Calendar year", "Jan-Dec"),
        Totals(17.5, 3),
        Filled(10, "INC-1", Lei1, 10.25, 2), Filled(11, "INC-1", Lei2, 2, 1), Filled(12, "INC-2", Lei3, 5.25, 0),
        Incident(13),
    ];

    /// <summary>Runs the GCL v02 profile over current vs template rows.</summary>
    public static IReadOnlyList<ValidationFinding> Run(
        IReadOnlyList<GclRow> current, IReadOnlyList<GclRow>? template = null,
        IReadOnlyDictionary<string, FindingEvaluation>? overrides = null) =>
        ValidationPipeline.RunFromAlignedGated(
            GclAligner.Align(current, template ?? TemplateRows()),
            GclV02Profile.Build(Structure()),
            overrides ?? new Dictionary<string, FindingEvaluation>(),
            new List<TaskMessage>(), CancellationToken.None).Findings;
}
