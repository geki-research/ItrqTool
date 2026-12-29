using ClosedXML.Excel;
using ItrqTool.Integration.Tests.WorksheetStructure;

namespace ItrqTool.Integration.Tests.RlqV01;

/// <summary>
/// Builds the three RLQ workbooks consumed by <c>rlq-v01-validation-trial.json</c> and the
/// synthetic config JSON that wires the task to them. Reuses the fixed merged-cell/multi-row
/// layout defined by <see cref="RlqV01WorkbookWriter"/> (frozen): 2 sections, 4 questions,
/// Q3 is multi-row (rows 8–10).
/// <para>
/// Config JSON is generated at test runtime and written to the temp configs directory — no
/// production config asset is committed (the real production config awaits real section-row
/// ranges, chunk 2).
/// </para>
/// <para>
/// Zero-findings guarantee: the RLQ_v01 profile carries an empty finding catalogue, so any
/// correctly parsed trio produces zero findings regardless of field values.
/// </para>
/// </summary>
public static class RlqV01BaselineFactory
{
    // Column mapping mirrors RlqV01WorkbookWriter.Config() exactly.
    private const string QNumberCol  = "C";
    private const string TextCol     = "D";
    private const string GuidanceCol = "E";
    private const string ReqTypeCol  = "F";
    private const string PrevAnsCol  = "G";
    private const string AnsCol      = "H";
    private const string ReqExpCol   = "I";
    private const string PrevExpCol  = "J";
    private const string CurExpCol   = "K";
    private const string MatChgCol   = "L";
    private const string PrvdByCol   = "O";
    private const string XrefIdCol   = "Q";

    // Fixed XrefIds matching the RlqV01WorkbookWriter layout.
    private static readonly (int Row, string XrefId)[] SingleRowQuestions =
    [
        (6,  "x1"),
        (7,  "x2"),
        (13, "x4"),
    ];

    // Q3 spans rows 8–10 (3 explanation rows).
    private const int Q3AnchorRow   = 8;
    private const int Q3LastRow     = 10;
    private const string Q3XrefId   = "x3";

    private static readonly int[] Q3Rows = [8, 9, 10];
    private static readonly string[] MergedCols = ["C", "D", "E", "F", "G", "H", "L", "O"];

    /// <summary>
    /// The synthetic structure file (<c>configs/rlq-v01.json</c> with the fixture's two sections,
    /// header rows 5 and 12). Write it to the test directory and name it in both structure-file
    /// parameters (<see cref="RlqV01.RlqStructureTestJson.TaskParameters"/>).
    /// </summary>
    public static string SyntheticStructureJson => RlqV01.RlqStructureTestJson.WithSyntheticSections("v01");

    /// <summary>The task parameters naming <paramref name="structurePath"/> for both years.</summary>
    public static Dictionary<string, string> TaskParameters(string structurePath, string? previousStructurePath = null) =>
        RlqV01.RlqStructureTestJson.TaskParameters("v01", structurePath, previousStructurePath);

    /// <summary>Writes the current-response workbook (all answer/explanation fields filled).</summary>
    public static void WriteCurrent(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");
        WriteCurrentBody(ws);
        ApplyAnswerDv(ws);
        ApplyMaterialChangeDv(ws);
        wb.SaveAs(outputPath);
    }

    /// <summary>
    /// Writes the current-response body onto <paramref name="ws"/>: section headers, all four
    /// questions' once-per-question columns (C/D/E/F/G/H/L/O), the Q3 per-row I/J/K explanation
    /// rows, the Q3 merges, and the Q column on every row. H answer values are whole-number integers
    /// (x1=1, x2=2, x3=3, x4=4) conforming to the WholeNumber ≥ 0 answer DV. No data validation
    /// is applied; the caller is responsible for DV.
    /// </summary>
    internal static void WriteCurrentBody(IXLWorksheet ws)
    {
        WriteSectionHeaders(ws);

        // Single-row questions — H answers: 1, 2, 4 (whole-number, DV-conforming).
        foreach (var (row, xref) in SingleRowQuestions)
        {
            int answer = row switch { 6 => 1, 7 => 2, 13 => 4, _ => 0 };
            WriteOncePerQuestion(ws, row, number: xref, text: $"Question {xref} text",
                suffix: xref, answer: answer);
            ws.Cell(row, XrefIdCol).Value = xref;
            ws.Cell(row, CurExpCol).Value = $"Current explanation for {xref}.";
        }

        // Q3 multi-row: merged once-per-question on anchor row (H answer: 3), explanation per row.
        WriteOncePerQuestion(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text",
            suffix: Q3XrefId, answer: 3);
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value  = $"req3_{row}";
            ws.Cell(row, PrevExpCol).Value = $"prev3_{row}";
            ws.Cell(row, CurExpCol).Value  = $"cur3_{row}";
        }
        ApplyQ3Merges(ws);
    }

    /// <summary>Writes the empty-template workbook (same structure; answer and explanation cells blank).</summary>
    public static void WriteTemplate(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");

        WriteSectionHeaders(ws);

        foreach (var (row, xref) in SingleRowQuestions)
        {
            WriteOncePerQuestionTemplate(ws, row, number: xref, text: $"Question {xref} text");
            ws.Cell(row, XrefIdCol).Value = xref;
            // Answer (H) and explanations (J/K) intentionally blank; these questions request none (I)
        }

        WriteOncePerQuestionTemplate(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text");
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value = $"req3_{row}";   // the auditor's text, as in the response
        }
        ApplyQ3Merges(ws);

        ApplyAnswerDv(ws);
        ApplyMaterialChangeDv(ws);
        wb.SaveAs(outputPath);
    }

    /// <summary>Writes the previous-response workbook (same XrefIds and question text; prior-year answers).</summary>
    public static void WritePrevious(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");

        WriteSectionHeaders(ws);

        // Single-row questions — H answers MATCH current (x1=1, x2=2, x4=4), so a confidently-matched
        // (Agree) clean baseline has ZERO cross-year deviation (finding 6a). Prior to 6a these were
        // offset (10/20/40); the offset is removed because the deviation check would otherwise flag
        // every Agree row. Cross-year text/key matching is unaffected (XrefIds + text unchanged).
        foreach (var (row, xref) in SingleRowQuestions)
        {
            int answer = row switch { 6 => 1, 7 => 2, 13 => 4, _ => 0 };
            WriteOncePerQuestion(ws, row, number: xref, text: $"Question {xref} text",
                suffix: xref, answer: answer);
            ws.Cell(row, XrefIdCol).Value = xref;
            ws.Cell(row, CurExpCol).Value = $"Previous year explanation for {xref}.";
        }

        // Q3 multi-row — H answer MATCHES current (3): zero cross-year deviation on the clean baseline.
        WriteOncePerQuestion(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text",
            suffix: Q3XrefId, answer: 3);
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value  = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value  = $"prev_req3_{row}";
            ws.Cell(row, PrevExpCol).Value = $"prev_prev3_{row}";
            ws.Cell(row, CurExpCol).Value  = $"prev_cur3_{row}";
        }
        ApplyQ3Merges(ws);

        ApplyAnswerDv(ws);
        ApplyMaterialChangeDv(ws);
        wb.SaveAs(outputPath);
    }

    private static void WriteSectionHeaders(IXLWorksheet ws)
    {
        ws.Cell(5,  TextCol).Value = "Section One";
        ws.Cell(12, TextCol).Value = "Section Two";
    }

    private static void WriteOncePerQuestion(
        IXLWorksheet ws, int row, string number, string text, string suffix,
        int answer)
    {
        ws.Cell(row, QNumberCol).Value  = number;
        ws.Cell(row, TextCol).Value     = text;
        ws.Cell(row, GuidanceCol).Value = $"Guidance {suffix}.";
        ws.Cell(row, ReqTypeCol).Value  = $"Document{suffix}";
        ws.Cell(row, PrevAnsCol).Value  = $"prev_{suffix}";
        ws.Cell(row, AnsCol).Value      = answer;
        ws.Cell(row, MatChgCol).Value   = "No";
        ws.Cell(row, PrvdByCol).Value   = "TestOU";
    }

    private static void WriteOncePerQuestionTemplate(
        IXLWorksheet ws, int row, string number, string text)
    {
        ws.Cell(row, QNumberCol).Value  = number;
        ws.Cell(row, TextCol).Value     = text;
        ws.Cell(row, GuidanceCol).Value = $"Guidance {number}.";
        ws.Cell(row, ReqTypeCol).Value  = $"Document{number}";
        // PreviousAnswer (G), Answer (H), MaterialChange (L), ProvidedBy (O) intentionally blank
    }

    private static void ApplyQ3Merges(IXLWorksheet ws)
    {
        foreach (var col in MergedCols)
            ws.Range($"{col}{Q3AnchorRow}:{col}{Q3LastRow}").Merge();
    }

    private static void ApplyAnswerDv(IXLWorksheet ws)
    {
        // Answer DV (H) on each question's anchor row, mirroring RlqV01WorkbookWriter.
        foreach (var (row, _) in SingleRowQuestions)
            ws.Cell(row, AnsCol).CreateDataValidation().WholeNumber.EqualOrGreaterThan(0);
        ws.Cell(Q3AnchorRow, AnsCol).CreateDataValidation().WholeNumber.EqualOrGreaterThan(0);
    }

    private static void ApplyMaterialChangeDv(IXLWorksheet ws)
    {
        // Material-change DV (L) — List Yes,No — on each question's anchor row.
        // Applied to all three workbooks so the frozen-constraint check stays silent on clean baseline.
        foreach (var (row, _) in SingleRowQuestions)
            ws.Cell(row, MatChgCol).CreateDataValidation().List("\"Yes,No\"");
        ws.Cell(Q3AnchorRow, MatChgCol).CreateDataValidation().List("\"Yes,No\"");
    }

    // ── Range-ref fixture variant (5a-iv) ─────────────────────────────────────────────────────
    // These three methods mirror WriteCurrent/WriteTemplate/WritePrevious but apply the
    // material-change (L) DV as a range-ref List sourced from a "Lists" backing sheet instead
    // of the inline "Yes,No" string. The "Lists" sheet (A1="Yes", A2="No") is added to each
    // workbook; the DV formula becomes Lists!$A$1:$A$2 — the same shape the step-0 probe
    // observed. The answer DV (H) stays WholeNumber (unchanged). The 5a-iii inline fixtures
    // (WriteCurrent/WriteTemplate/WritePrevious) are UNTOUCHED.

    private const string ListsSheetName = "Lists";

    /// <summary>Adds a "Lists" sheet with A1="Yes", A2="No" and returns it.</summary>
    private static IXLWorksheet AddListsSheet(XLWorkbook wb)
    {
        var ls = wb.Worksheets.Add(ListsSheetName);
        ls.Cell("A1").Value = "Yes";
        ls.Cell("A2").Value = "No";
        return ls;
    }

    /// <summary>
    /// Applies material-change (L) DV as a range-ref List sourced from <paramref name="listsWs"/>
    /// A1:A2, on each question anchor row.
    /// </summary>
    private static void ApplyMaterialChangeDvRangeRef(IXLWorksheet ws, IXLWorksheet listsWs)
    {
        foreach (var (row, _) in SingleRowQuestions)
            ws.Cell(row, MatChgCol).CreateDataValidation().List(listsWs.Range("A1:A2"));
        ws.Cell(Q3AnchorRow, MatChgCol).CreateDataValidation().List(listsWs.Range("A1:A2"));
    }

    /// <summary>
    /// Writes the current-response workbook with range-ref L DV (5a-iv fixture).
    /// Reuses <see cref="WriteCurrentBody"/> for the body; answer DV stays WholeNumber.
    /// </summary>
    public static void WriteCurrentRangeRef(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var listsWs = AddListsSheet(wb);
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");
        WriteCurrentBody(ws);
        ApplyAnswerDv(ws);
        ApplyMaterialChangeDvRangeRef(ws, listsWs);
        wb.SaveAs(outputPath);
    }

    /// <summary>
    /// Writes the empty-template workbook with range-ref L DV (5a-iv fixture).
    /// </summary>
    public static void WriteTemplateRangeRef(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var listsWs = AddListsSheet(wb);
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");

        WriteSectionHeaders(ws);

        foreach (var (row, xref) in SingleRowQuestions)
        {
            WriteOncePerQuestionTemplate(ws, row, number: xref, text: $"Question {xref} text");
            ws.Cell(row, XrefIdCol).Value = xref;
        }

        WriteOncePerQuestionTemplate(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text");
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value = $"req3_{row}";   // the auditor's text, as in the response
        }
        ApplyQ3Merges(ws);

        ApplyAnswerDv(ws);
        ApplyMaterialChangeDvRangeRef(ws, listsWs);
        wb.SaveAs(outputPath);
    }

    /// <summary>
    /// Writes the previous-response workbook with range-ref L DV (5a-iv fixture).
    /// Previous H MATCHES current (x1=1, x2=2, x4=4, x3=3): the cross-year clean baseline has zero
    /// answer deviation (finding 6a), matching the inline <see cref="WritePrevious"/> realignment.
    /// </summary>
    public static void WritePreviousRangeRef(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var listsWs = AddListsSheet(wb);
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");

        WriteSectionHeaders(ws);

        foreach (var (row, xref) in SingleRowQuestions)
        {
            int answer = row switch { 6 => 1, 7 => 2, 13 => 4, _ => 0 };
            WriteOncePerQuestion(ws, row, number: xref, text: $"Question {xref} text",
                suffix: xref, answer: answer);
            ws.Cell(row, XrefIdCol).Value = xref;
            ws.Cell(row, CurExpCol).Value = $"Previous year explanation for {xref}.";
        }

        WriteOncePerQuestion(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text",
            suffix: Q3XrefId, answer: 3);
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value  = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value  = $"prev_req3_{row}";
            ws.Cell(row, PrevExpCol).Value = $"prev_prev3_{row}";
            ws.Cell(row, CurExpCol).Value  = $"prev_cur3_{row}";
        }
        ApplyQ3Merges(ws);

        ApplyAnswerDv(ws);
        ApplyMaterialChangeDvRangeRef(ws, listsWs);
        wb.SaveAs(outputPath);
    }

    // ── Named-range fixture variant (5b) ──────────────────────────────────────────────────────
    // Mirrors the range-ref variant but applies the material-change (L) DV as a List sourced
    // from a workbook-scoped defined name ("MaterialChangeList") rather than a direct range ref.
    // The "Lists" sheet (A1="Yes", A2="No") and the name are added to each workbook; the DV
    // formula is "=MaterialChangeList". The range-ref and inline fixtures are UNTOUCHED.

    private const string NamedRangeName = "MaterialChangeList";

    /// <summary>
    /// Applies material-change (L) DV as a named-range List on each question anchor row.
    /// The workbook must already have <paramref name="listsWs"/> and the name
    /// <c>MaterialChangeList</c> defined before this is called.
    /// </summary>
    private static void ApplyMaterialChangeDvNamedRange(IXLWorksheet ws)
    {
        foreach (var (row, _) in SingleRowQuestions)
            ws.Cell(row, MatChgCol).CreateDataValidation().List($"={NamedRangeName}");
        ws.Cell(Q3AnchorRow, MatChgCol).CreateDataValidation().List($"={NamedRangeName}");
    }

    /// <summary>
    /// Writes the current-response workbook with named-range L DV (5b fixture).
    /// Reuses <see cref="WriteCurrentBody"/> for the body; answer DV stays WholeNumber.
    /// </summary>
    public static void WriteCurrentNamedRange(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var listsWs = AddListsSheet(wb);
        wb.DefinedNames.Add(NamedRangeName, listsWs.Range("A1:A2"));
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");
        WriteCurrentBody(ws);
        ApplyAnswerDv(ws);
        ApplyMaterialChangeDvNamedRange(ws);
        wb.SaveAs(outputPath);
    }

    /// <summary>
    /// Writes the empty-template workbook with named-range L DV (5b fixture).
    /// </summary>
    public static void WriteTemplateNamedRange(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var listsWs = AddListsSheet(wb);
        wb.DefinedNames.Add(NamedRangeName, listsWs.Range("A1:A2"));
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");

        WriteSectionHeaders(ws);

        foreach (var (row, xref) in SingleRowQuestions)
        {
            WriteOncePerQuestionTemplate(ws, row, number: xref, text: $"Question {xref} text");
            ws.Cell(row, XrefIdCol).Value = xref;
        }

        WriteOncePerQuestionTemplate(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text");
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value = $"req3_{row}";   // the auditor's text, as in the response
        }
        ApplyQ3Merges(ws);

        ApplyAnswerDv(ws);
        ApplyMaterialChangeDvNamedRange(ws);
        wb.SaveAs(outputPath);
    }

    /// <summary>
    /// Writes the previous-response workbook with named-range L DV (5b fixture).
    /// Previous H MATCHES current (x1=1, x2=2, x4=4, x3=3): the cross-year clean baseline has zero
    /// answer deviation (finding 6a), matching the inline <see cref="WritePrevious"/> realignment.
    /// </summary>
    public static void WritePreviousNamedRange(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var listsWs = AddListsSheet(wb);
        wb.DefinedNames.Add(NamedRangeName, listsWs.Range("A1:A2"));
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");

        WriteSectionHeaders(ws);

        foreach (var (row, xref) in SingleRowQuestions)
        {
            int answer = row switch { 6 => 1, 7 => 2, 13 => 4, _ => 0 };
            WriteOncePerQuestion(ws, row, number: xref, text: $"Question {xref} text",
                suffix: xref, answer: answer);
            ws.Cell(row, XrefIdCol).Value = xref;
            ws.Cell(row, CurExpCol).Value = $"Previous year explanation for {xref}.";
        }

        WriteOncePerQuestion(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text",
            suffix: Q3XrefId, answer: 3);
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value  = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value  = $"prev_req3_{row}";
            ws.Cell(row, PrevExpCol).Value = $"prev_prev3_{row}";
            ws.Cell(row, CurExpCol).Value  = $"prev_cur3_{row}";
        }
        ApplyQ3Merges(ws);

        ApplyAnswerDv(ws);
        ApplyMaterialChangeDvNamedRange(ws);
        wb.SaveAs(outputPath);
    }

    // ── Decimal-DV comma-decimal variant (BLG-0022 native-integration proof) ──────────────────
    // A Decimal answer-DV (H) trio whose answer values, when the reader runs under a comma-decimal
    // culture (de-DE), render COMMA-FORM text ("9,1") on GENUINELY-NUMERIC cells (NativeValue is a
    // real double). This defeats the FIXTURE VACUITY TRAP: the old invariant text-parse misreads the
    // comma (Float rejects it → false NotConformant; Float|AllowThousands eats it → corrupt operand),
    // while the landed native path reads the double directly. The comma-form rendering is NOT baked
    // into the file (the xlsx stores a plain number); it is produced at READ time by executing the
    // task under de-DE — the technique the callers own. See the perturbation tests for the scope.
    //
    // ONE trio serves four scenarios, one per row (all clean except the intended finding on its row):
    //   H6  (x1): conformance in-range      cur 9.1   / prev 9.1   → conformant native; false-reject text
    //   H7  (x2): conformance out-of-range  cur 150.5 / prev 150.5 → NotConformant native (a real finding)
    //   H8  (x3): deviation D10             cur 3.75  / prev 2.5    → native 50% / text 1400% (both emit)
    //   H13 (x4): deviation flip            cur 1.55  / prev 1.5    → native 3% (absent) / text 933% (fab.)
    // Answer DV is Decimal Between(0,100) on every anchor row of all three workbooks (frozen-constraint
    // stays silent). Material-change (L) reuses the inline "Yes,No" list. The inline / range-ref /
    // named-range variants above are UNTOUCHED (additive-only guardrail).

    public const int    DecX1Row = 6, DecX2Row = 7, DecX3Row = Q3AnchorRow, DecX4Row = 13;
    public const double DecCurX1 = 9.1,   DecPrevX1 = 9.1;   // conformance in-range
    public const double DecCurX2 = 150.5, DecPrevX2 = 150.5; // conformance out-of-range
    public const double DecCurX3 = 3.75,  DecPrevX3 = 2.5;   // deviation D10 (native 50% vs text 1400%)
    public const double DecCurX4 = 1.55,  DecPrevX4 = 1.5;   // deviation flip (native 3% absent vs text 933%)

    /// <summary>Answer DV (H) = Decimal Between(0,100) on each question anchor row.</summary>
    private static void ApplyAnswerDvDecimal(IXLWorksheet ws)
    {
        foreach (var (row, _) in SingleRowQuestions)
            ws.Cell(row, AnsCol).CreateDataValidation().Decimal.Between(0, 100);
        ws.Cell(Q3AnchorRow, AnsCol).CreateDataValidation().Decimal.Between(0, 100);
    }

    /// <summary>Once-per-question writer whose H answer is a numeric <c>double</c> (Decimal variant).</summary>
    private static void WriteOncePerQuestionDecimal(
        IXLWorksheet ws, int row, string number, string text, string suffix, double answer)
    {
        ws.Cell(row, QNumberCol).Value  = number;
        ws.Cell(row, TextCol).Value     = text;
        ws.Cell(row, GuidanceCol).Value = $"Guidance {suffix}.";
        ws.Cell(row, ReqTypeCol).Value  = $"Document{suffix}";
        ws.Cell(row, PrevAnsCol).Value  = $"prev_{suffix}";
        ws.Cell(row, AnsCol).Value      = answer;   // numeric → NativeValue double; comma-form text under de-DE
        ws.Cell(row, MatChgCol).Value   = "No";
        ws.Cell(row, PrvdByCol).Value   = "TestOU";
    }

    /// <summary>
    /// Writes the Decimal-variant body (shared by current + previous — same XrefIds and question text
    /// so every question is cross-year Agree). <paramref name="expPrefix"/> distinguishes the
    /// explanation text between the two workbooks; the four H answers are supplied per row.
    /// </summary>
    private static void WriteDecimalBody(
        IXLWorksheet ws, double hX1, double hX2, double hX3, double hX4, string expPrefix)
    {
        WriteSectionHeaders(ws);

        double HFor(string xref) => xref switch { "x1" => hX1, "x2" => hX2, "x4" => hX4, _ => 0 };

        foreach (var (row, xref) in SingleRowQuestions)
        {
            WriteOncePerQuestionDecimal(ws, row, number: xref, text: $"Question {xref} text",
                suffix: xref, answer: HFor(xref));
            ws.Cell(row, XrefIdCol).Value = xref;
            ws.Cell(row, CurExpCol).Value = $"{expPrefix} explanation for {xref}.";
        }

        // Q3 (x3) multi-row: H on anchor row 8; I/J/K per row so explanation-completeness stays silent.
        WriteOncePerQuestionDecimal(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text",
            suffix: Q3XrefId, answer: hX3);
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value  = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value  = $"{expPrefix}_req3_{row}";
            ws.Cell(row, PrevExpCol).Value = $"{expPrefix}_prev3_{row}";
            ws.Cell(row, CurExpCol).Value  = $"{expPrefix}_cur3_{row}";
        }
        ApplyQ3Merges(ws);
    }

    /// <summary>Writes the current-response workbook, Decimal-DV variant (cur H = 9.1/150.5/3.75/1.55).</summary>
    public static void WriteCurrentDecimal(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");
        WriteDecimalBody(ws, DecCurX1, DecCurX2, DecCurX3, DecCurX4, expPrefix: "cur");
        ApplyAnswerDvDecimal(ws);
        ApplyMaterialChangeDv(ws);
        wb.SaveAs(outputPath);
    }

    /// <summary>Writes the empty-template workbook, Decimal-DV variant (H blank; Decimal Between(0,100) DV).</summary>
    public static void WriteTemplateDecimal(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");

        WriteSectionHeaders(ws);
        foreach (var (row, xref) in SingleRowQuestions)
        {
            WriteOncePerQuestionTemplate(ws, row, number: xref, text: $"Question {xref} text");
            ws.Cell(row, XrefIdCol).Value = xref;
        }
        WriteOncePerQuestionTemplate(ws, Q3AnchorRow, number: Q3XrefId, text: "Question x3 text");
        foreach (var row in Q3Rows)
        {
            ws.Cell(row, XrefIdCol).Value = Q3XrefId;
            ws.Cell(row, ReqExpCol).Value = $"cur_req3_{row}";   // the auditor's text, as in the response
        }
        ApplyQ3Merges(ws);

        ApplyAnswerDvDecimal(ws);
        ApplyMaterialChangeDv(ws);
        wb.SaveAs(outputPath);
    }

    /// <summary>Writes the previous-response workbook, Decimal-DV variant (prev H = 9.1/150.5/2.5/1.5).</summary>
    public static void WritePreviousDecimal(string outputPath, bool stampHeader = true)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add(RlqV01WorkbookWriter.SheetName);
        if (stampHeader) StructureHeaderStamper.Stamp(ws, "rlq", "v01");
        WriteDecimalBody(ws, DecPrevX1, DecPrevX2, DecPrevX3, DecPrevX4, expPrefix: "prev");
        ApplyAnswerDvDecimal(ws);
        ApplyMaterialChangeDv(ws);
        wb.SaveAs(outputPath);
    }
}
