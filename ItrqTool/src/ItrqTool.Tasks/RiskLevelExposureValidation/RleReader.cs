using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

/// <summary>
/// A configured domain whose name cell does not show the configured name. <see cref="ActualName"/> is
/// null for an empty cell.
/// </summary>
public sealed record RleDomainHeaderMismatch(int Row, string NameColumn, string ExpectedName, string? ActualName);

/// <summary>One workbook read with its structure file: a question per configured domain, plus the
/// domains whose name cell did not match.</summary>
public sealed record RleReadResult(
    IReadOnlyList<RleQuestion> Questions,
    IReadOnlyList<RleDomainHeaderMismatch> HeaderMismatches);

/// <summary>
/// Reads one RLE workbook at the cells its structure file declares — and only there. A single
/// blank-safe <see cref="IExcelStructureReader.ReadCells"/> call fetches every domain's name cell
/// (row n) and answer cells (row n+1); the cells carry their data validation, so no separate DV pass
/// is needed. A G list that references cells or a defined name is resolved with
/// <see cref="DvRangeRefResolver"/>, as the RLQ validators do.
/// </summary>
/// <remarks>
/// Conservative posture: an EMPTY name cell is a mismatch, like a wrong name — the workbook does not
/// show the domain where the structure file says it is.
/// </remarks>
public static class RleReader
{
    public static RleReadResult Read(
        IExcelStructureReader reader, string path, RleStructure structure, bool resolveLists = true)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(structure);

        var c = structure.Columns!;
        var nameCol    = c.Domain!.Column!.ToUpperInvariant();
        var prevAnsCol = c.PreviousAnswer!.Column!.ToUpperInvariant();
        var prevExpCol = c.PreviousExplanation!.Column!.ToUpperInvariant();
        var ansCol     = c.Answer!.Column!.ToUpperInvariant();
        var expCol     = c.Explanation!.Column!.ToUpperInvariant();
        var byCol      = c.ProvidedBy!.Column!.ToUpperInvariant();
        var sheet      = structure.SheetName!;
        var domains    = structure.DomainList;

        var addresses = new List<string>();
        foreach (var d in domains)
        {
            addresses.Add($"{nameCol}{d.Row}");
            foreach (var col in new[] { prevAnsCol, prevExpCol, ansCol, expCol, byCol })
                addresses.Add($"{col}{d.AnswerRow}");
        }
        var cells = reader.ReadCells(path, sheet, addresses);
        OverlappingRuleCollector.Note(reader, path, sheet, cells);

        ExcelCellStructure? Cell(string col, int row) => cells.GetValueOrDefault($"{col}{row}");
        string? Text(string col, int row) => Blank(Cell(col, row)?.TextValue);

        var questions = new List<RleQuestion>(domains.Count);
        var mismatches = new List<RleDomainHeaderMismatch>();
        foreach (var d in domains)
        {
            var actualName = Text(nameCol, d.Row!.Value);
            if (!string.Equals(actualName?.Trim(), d.Name, StringComparison.Ordinal))
                mismatches.Add(new RleDomainHeaderMismatch(d.Row.Value, nameCol, d.Name!, actualName));

            var answer = Cell(ansCol, d.AnswerRow);
            var dvType = answer?.DataValidationType;
            var dvFormula = answer?.DataValidationFormula;
            questions.Add(new RleQuestion
            {
                RowNumber           = d.AnswerRow,
                Domain              = d.Name!,
                PreviousAnswer      = Text(prevAnsCol, d.AnswerRow),
                PreviousExplanation = Text(prevExpCol, d.AnswerRow),
                Answer              = Blank(answer?.TextValue),
                AnswerNativeValue   = answer?.NativeValue,
                Explanation         = Text(expCol, d.AnswerRow),
                ProvidedBy          = Text(byCol, d.AnswerRow),
                AnswerDvType        = dvType,
                AnswerDvOperator    = answer?.DataValidationOperator,
                AnswerDvFormula     = dvFormula,
                AnswerDvFormula2    = answer?.DataValidationFormula2,
                AnswerDvListValues  =
                    string.Equals(dvType, "List", StringComparison.OrdinalIgnoreCase)
                    && DvListParser.ClassifySource(dvFormula ?? "") == DvListSourceKind.Inline
                        ? DvListParser.ParseInline(dvFormula ?? "")
                        : null,
            });
        }

        // No check uses the lists of the previous response (resolveLists = false).
        var resolved = !resolveLists ? questions : DvRangeRefResolver.Resolve(
            reader, path, sheet, questions,
            dvTypeSelector:            q => q.AnswerDvType,
            dvFormulaSelector:         q => q.AnswerDvFormula,
            currentListValuesSelector: q => q.AnswerDvListValues,
            stampListValues:           (q, values) => q with { AnswerDvListValues = values });

        return new RleReadResult(resolved, mismatches);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
