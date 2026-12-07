using ClosedXML.Excel;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// Builds the workbook trio for GD v02 validation with a v01 previous year
/// (GeneralDataValidation_v02_prev_v01): a v02 current response, a v02 empty template and a v01
/// previous response.
/// <para>
/// The v02 workbooks are DERIVED from the matching <see cref="GdV01BaselineFactory"/> writer: the v01
/// workbook is written, then one column is inserted before M. That is exactly the v01→v02 template
/// change (new column M = how-explanation; provided-by O→P, xref Q→R; rows unchanged), so every v01
/// fixture variant (baseline, range-ref, named-range, decimal) exists in v02 form with identical
/// content. The header row is re-stamped for ("gd","v02"), and in a CURRENT response M is filled on
/// every answer whose L is "Yes" so the clean trio stays zero-findings under Rule 1.
/// The previous response is the unchanged v01 workbook (<see cref="GdV01BaselineFactory.WritePrevious"/>).
/// </para>
/// </summary>
public static class GdV02PrevV01BaselineFactory
{
    public const string SheetName = GdV01WorkbookWriter.SheetName;

    // Answer anchor rows of the shared geometry (G-CO: Q1 row 4; G-ST: Q2:A-01 row 11, Q2:A-02 row 12).
    public const int Q1Row = 4, Q2A01Row = 11, Q2A02Row = 12;

    /// <summary>The v02 config matching the derived current/template workbooks.</summary>
    public static GdV02Config Config() => Config(["Yes"]);

    /// <summary><see cref="Config()"/> with different MaterialChangeExplanationTriggers.</summary>
    public static GdV02Config Config(IReadOnlyList<string> triggers)
    {
        var v01 = GdV01WorkbookWriter.Config();
        return new GdV02Config
        {
            QuestionNumberColumn       = v01.QuestionNumberColumn,
            TextColumn                 = v01.TextColumn,
            GuidanceColumn             = v01.GuidanceColumn,
            RequestedTypeColumn        = v01.RequestedTypeColumn,
            PreviousAnswerColumn       = v01.PreviousAnswerColumn,
            AnswerColumn               = v01.AnswerColumn,
            RequestedExplanationColumn = v01.RequestedExplanationColumn,
            PreviousExplanationColumn  = v01.PreviousExplanationColumn,
            CurrentExplanationColumn   = v01.CurrentExplanationColumn,
            MaterialChangeColumn       = v01.MaterialChangeColumn,
            HowExplanationColumn       = "M",
            ProvidedByColumn           = "P",
            XrefIdColumn               = "R",
            SheetName                  = SheetName,
            Sections                   = v01.Sections,
            DeviationThreshold         = v01.DeviationThreshold,
            MaterialChangeExplanationTriggers = triggers,
        };
    }

    /// <summary>The v01 config of the previous response (= the GD v01 fixtures' config).</summary>
    public static GdV01Config PreviousConfig() => GdV01WorkbookWriter.Config();

    /// <summary>Synthetic v02 config JSON matching <see cref="Config()"/> (for task-based tests).</summary>
    public const string SyntheticCurrentConfigJson = """
        {
          "QuestionNumberColumn": "C",
          "TextColumn": "D",
          "GuidanceColumn": "E",
          "RequestedTypeColumn": "F",
          "PreviousAnswerColumn": "G",
          "AnswerColumn": "H",
          "RequestedExplanationColumn": "I",
          "PreviousExplanationColumn": "J",
          "CurrentExplanationColumn": "K",
          "MaterialChangeColumn": "L",
          "HowExplanationColumn": "M",
          "ProvidedByColumn": "P",
          "XrefIdColumn": "R",
          "SheetName": "General Data",
          "Sections": [
            { "HeaderRow": 3,  "FirstDataRow": 4,  "LastDataRow": 9,  "ExpectedName": "G-CO", "MaterialChangeRequired": false },
            { "HeaderRow": 10, "FirstDataRow": 11, "LastDataRow": 43, "ExpectedName": "G-ST", "MaterialChangeRequired": true }
          ],
          "DeviationThreshold": 0.25,
          "MaterialChangeExplanationTriggers": ["Yes"],
          "SeverityOverrides": {}
        }
        """;

    /// <summary>Synthetic v01 config JSON for the previous response (= the GD v01 trial config).</summary>
    public const string SyntheticPreviousConfigJson = GdV01BaselineFactory.SyntheticConfigJson;

    // ── v02 current / template writers (derived from the v01 writers) ───────────────────────────

    public static void WriteCurrent(string path)            => Current(path, p => GdV01BaselineFactory.WriteCurrent(p));
    public static void WriteTemplate(string path)           => Template(path, p => GdV01BaselineFactory.WriteTemplate(p));
    public static void WriteCurrentHRangeRef(string path)   => Current(path, p => GdV01BaselineFactory.WriteCurrentHRangeRef(p));
    public static void WriteTemplateHRangeRef(string path)  => Template(path, p => GdV01BaselineFactory.WriteTemplateHRangeRef(p));
    public static void WriteCurrentLRangeRef(string path)   => Current(path, p => GdV01BaselineFactory.WriteCurrentLRangeRef(p));
    public static void WriteTemplateLRangeRef(string path)  => Template(path, p => GdV01BaselineFactory.WriteTemplateLRangeRef(p));
    public static void WriteCurrentHNamedRange(string path) => Current(path, p => GdV01BaselineFactory.WriteCurrentHNamedRange(p));
    public static void WriteTemplateHNamedRange(string path) => Template(path, p => GdV01BaselineFactory.WriteTemplateHNamedRange(p));

    /// <summary>The v01 previous response (unchanged GD v01 baseline).</summary>
    public static void WritePrevious(string path) => GdV01BaselineFactory.WritePrevious(path);

    // Decimal-trio constants, re-exported from the v01 factory (same rows and values).
    public const int    DecQ1Row = GdV01BaselineFactory.DecQ1Row, DecQ2A01Row = GdV01BaselineFactory.DecQ2A01Row,
                        DecQ2A02Row = GdV01BaselineFactory.DecQ2A02Row;
    public const double DecInRange = GdV01BaselineFactory.DecInRange, DecOutOfRange = GdV01BaselineFactory.DecOutOfRange;
    public const double DecD10Cur  = GdV01BaselineFactory.DecD10Cur,  DecD10Prev = GdV01BaselineFactory.DecD10Prev;
    public const double DecFlipCur = GdV01BaselineFactory.DecFlipCur, DecFlipPrev = GdV01BaselineFactory.DecFlipPrev;

    /// <summary>Decimal CONFORMANCE trio (see <see cref="GdV01BaselineFactory.WriteConformanceTrio"/>).</summary>
    public static void WriteConformanceTrio(string currentPath, string templatePath, string previousPath)
    {
        GdV01BaselineFactory.WriteConformanceTrio(currentPath, templatePath, previousPath);
        ConvertToV02(currentPath, fillHowExplanation: true);
        ConvertToV02(templatePath, fillHowExplanation: false);
    }

    /// <summary>Decimal DEVIATION trio (see <see cref="GdV01BaselineFactory.WriteDeviationTrio"/>).</summary>
    public static void WriteDeviationTrio(string currentPath, string templatePath, string previousPath)
    {
        GdV01BaselineFactory.WriteDeviationTrio(currentPath, templatePath, previousPath);
        ConvertToV02(currentPath, fillHowExplanation: true);
        ConvertToV02(templatePath, fillHowExplanation: false);
    }

    private static void Current(string path, Action<string> writeV01)
    {
        writeV01(path);
        ConvertToV02(path, fillHowExplanation: true);
    }

    private static void Template(string path, Action<string> writeV01)
    {
        writeV01(path);
        ConvertToV02(path, fillHowExplanation: false);
    }

    /// <summary>
    /// Turns a GD v01 workbook into the v02 layout in place: inserts column M (shifting the v01 columns
    /// from M onward one to the right — provided-by O→P, xref Q→R), re-stamps the v02 header row, and,
    /// for a current response, fills M on every answer row whose L is "Yes".
    /// </summary>
    public static void ConvertToV02(string path, bool fillHowExplanation)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet(SheetName);
        ws.Column("M").InsertColumnsBefore(1);
        StructureHeaderStamper.Stamp(ws, "gd", "v02");

        if (fillHowExplanation)
            foreach (var row in new[] { Q1Row, Q2A01Row, Q2A02Row })
                if (ws.Cell(row, "L").GetString() == "Yes")
                    ws.Cell(row, "M").Value = $"how changed (row {row})";

        wb.Save();
    }
}
