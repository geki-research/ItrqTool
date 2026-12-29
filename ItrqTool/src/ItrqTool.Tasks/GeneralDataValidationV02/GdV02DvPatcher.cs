using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;   // DvRangeRefResolver
using ItrqTool.Tasks.Shared;                             // DvListParser

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02DvPatcher — GD v02 fork of GdDvPatcher (type-only) ──
//
// Logic copied verbatim from the v01 class and retyped to GdV02Question / GdV02Answer (a sibling
// record of GdAnswer, not a subtype, so the v01 class cannot accept it). Behaviour, finding ids,
// messages and gates are identical to GdDvPatcher; see that file for the full design notes.
// Stamps the H (answer) and L (material-change) DV fields, the inline List values, and the native
// H value per answer at its AnchorRow, then resolves range-ref / named-range Lists per role.
// Column M (how-explanation) carries no DV, so it has no role here.
// Steps referenced below: 1 collect anchor rows; 2-3 read H/L and stamp DV + inline Lists + native;
// 4 resolve range-ref / named-range Lists per role.

public static class GdV02DvPatcher
{
    public static IReadOnlyList<GdV02Question> Patch(
        IExcelStructureReader reader,
        string filePath,
        string sheetName,
        GdV02Config config,
        IReadOnlyList<GdV02Question> questions)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(questions);

        var anchors = questions.SelectMany(q => q.Answers).Select(a => a.AnchorRow).ToList();
        if (anchors.Count == 0) return questions;

        int minRow = anchors.Min();
        int maxRow = anchors.Max();

        var answerCol = config.AnswerColumn.ToUpperInvariant();
        var matChgCol = config.MaterialChangeColumn.ToUpperInvariant();

        var hCells = reader.ReadCells(filePath, sheetName, [$"{answerCol}{minRow}:{answerCol}{maxRow}"]);
        var lCells = reader.ReadCells(filePath, sheetName, [$"{matChgCol}{minRow}:{matChgCol}{maxRow}"]);
        var answerCells = anchors.SelectMany(r => new[] { $"{answerCol}{r}", $"{matChgCol}{r}" }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        OverlappingRuleCollector.Note(reader, filePath, sheetName, hCells.Concat(lCells).Where(c => answerCells.Contains(c.Key)));

        var patched = questions
            .Select(q => q with { Answers = q.Answers.Select(a => StampInline(a, answerCol, matChgCol, hCells, lCells)).ToList() })
            .ToList();

        // Range-ref / named-range List resolution for List cells whose inline path is null.
        return ResolveRangeAndNamedLists(reader, filePath, sheetName, config, patched);
    }

    // Steps 2–3: stamp the 8 DV fields + the 2 inline-List value lists onto one answer from its
    // H/L cells at AnchorRow. Cells absent from the read (no DV applied) leave the fields null.
    private static GdV02Answer StampInline(
        GdV02Answer answer,
        string answerCol,
        string matChgCol,
        IReadOnlyDictionary<string, ExcelCellStructure> hCells,
        IReadOnlyDictionary<string, ExcelCellStructure> lCells)
    {
        var result = answer;

        if (hCells.TryGetValue($"{answerCol}{answer.AnchorRow}", out var h))
            result = result with
            {
                AnswerDvType       = h.DataValidationType,
                AnswerDvFormula    = h.DataValidationFormula,
                AnswerDvOperator   = h.DataValidationOperator,
                AnswerDvFormula2   = h.DataValidationFormula2,
                AnswerDvListValues = InlineListValues(h),
                // Native answer value stamped per-answer off the H cell (mirrors the DV strings
                // above; same cell, native rendering). Threaded into DV conformance as sourceNative
                // (BLG-0022/decimal-conformance). L (material-change) is a List DV → native never
                // fires there, so only H carries it.
                AnswerNativeValue  = h.NativeValue,
            };

        if (lCells.TryGetValue($"{matChgCol}{answer.AnchorRow}", out var l))
            result = result with
            {
                MaterialChangeDvType       = l.DataValidationType,
                MaterialChangeDvFormula    = l.DataValidationFormula,
                MaterialChangeDvOperator   = l.DataValidationOperator,
                MaterialChangeDvFormula2   = l.DataValidationFormula2,
                MaterialChangeDvListValues = InlineListValues(l),
            };

        return result;
    }

    // The inline-List idiom frozen in RlqV01Profile: a List-typed cell whose source classifies as
    // Inline → its parsed members; otherwise null (range-ref / named-range resolved in step 4).
    private static IReadOnlyList<string>? InlineListValues(ExcelCellStructure cell)
        => string.Equals(cell.DataValidationType, "List", StringComparison.OrdinalIgnoreCase)
           && DvListParser.ClassifySource(cell.DataValidationFormula ?? "") == DvListSourceKind.Inline
            ? DvListParser.ParseInline(cell.DataValidationFormula ?? "")
            : null;

    // ── range-ref / named-range List resolution ──
    // Per (answer, role) range-ref / named-range List resolution for List cells whose inline path
    // returned null. DvRangeRefResolver.Resolve<GdV02Answer> is called twice (once per role) on the
    // FLATTENED answer list, then resolved answers are re-stitched into questions by AnchorRow
    // (unique per answer). The resolver's early-exit guard (non-null currentListValuesSelector
    // result → skip) preserves inline-stamped values from steps 1–3.
    private static IReadOnlyList<GdV02Question> ResolveRangeAndNamedLists(
        IExcelStructureReader reader,
        string filePath,
        string sheetName,
        GdV02Config config,
        IReadOnlyList<GdV02Question> questions)
    {
        var allAnswers = questions.SelectMany(q => q.Answers).ToList();
        if (allAnswers.Count == 0) return questions;

        // Resolve H (answer) role.
        var resolved = DvRangeRefResolver.Resolve(
            reader, filePath, sheetName, allAnswers,
            dvTypeSelector:            a => a.AnswerDvType,
            dvFormulaSelector:         a => a.AnswerDvFormula,
            currentListValuesSelector: a => a.AnswerDvListValues,
            stampListValues:           (a, vals) => a with { AnswerDvListValues = vals });

        // Resolve L (material-change) role.
        resolved = DvRangeRefResolver.Resolve(
            reader, filePath, sheetName, resolved,
            a => a.MaterialChangeDvType,
            a => a.MaterialChangeDvFormula,
            a => a.MaterialChangeDvListValues,
            (a, vals) => a with { MaterialChangeDvListValues = vals });

        // Re-stitch resolved answers back into questions by AnchorRow (unique per answer).
        var byAnchorRow = resolved.ToDictionary(a => a.AnchorRow);
        return questions
            .Select(q => q with
            {
                Answers = q.Answers
                    .Select(a => byAnchorRow.TryGetValue(a.AnchorRow, out var r) ? r : a)
                    .ToList()
            })
            .ToList();
    }
}
