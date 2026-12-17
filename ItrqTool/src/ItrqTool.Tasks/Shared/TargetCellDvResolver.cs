using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;

namespace ItrqTool.Tasks.Shared;

/// <summary>
/// Builds the full DV rule (<see cref="TargetDvInfo"/>) of each addressed target cell for the
/// address-keyed inject tasks (CellRangeInject, StaticValueInject): an inline List is parsed here, a
/// range-ref / named-range List is resolved by the exact validation-path routine
/// (<see cref="DvRangeRefResolver"/>) against the target workbook.
/// </summary>
public static class TargetCellDvResolver
{
    /// <param name="cells">The target cells already read with <c>ReadCells</c> (the caller logs that read).
    /// An address with no entry gets an all-null rule (no DV).</param>
    /// <returns>Rules keyed by A1 address, case-insensitive.</returns>
    public static IReadOnlyDictionary<string, TargetDvInfo> Resolve(
        IExcelStructureReader reader,
        string templatePath,
        string sheetName,
        IReadOnlyList<string> addresses,
        IReadOnlyDictionary<string, ExcelCellStructure> cells)
    {
        IReadOnlyList<KeyedTargetDv<string>> targetDvInfos = addresses
            .Select(addr =>
            {
                cells.TryGetValue(addr, out var cell);
                return new KeyedTargetDv<string>(addr, new TargetDvInfo(
                    cell?.DataValidationType,
                    cell?.DataValidationOperator,
                    cell?.DataValidationFormula,
                    cell?.DataValidationFormula2,
                    cell is null ? null : InlineListValues(cell)));
            })
            .ToList();

        targetDvInfos = DvRangeRefResolver.Resolve(
            reader, templatePath, sheetName, targetDvInfos,
            dvTypeSelector:            h => h.Info.Type,
            dvFormulaSelector:         h => h.Info.Formula,
            currentListValuesSelector: h => h.Info.ListValues,
            stampListValues:           (h, vals) => h with { Info = h.Info with { ListValues = vals } });

        return targetDvInfos.ToDictionary(h => h.Key, h => h.Info, StringComparer.OrdinalIgnoreCase);
    }

    // Mirrors the inline-List idiom frozen in RlqV01Profile / GdDvPatcher: a List-typed cell whose source
    // classifies as Inline → its parsed members; otherwise null (range-ref / named-range resolved next).
    private static IReadOnlyList<string>? InlineListValues(ExcelCellStructure cell)
        => string.Equals(cell.DataValidationType, "List", StringComparison.OrdinalIgnoreCase)
           && DvListParser.ClassifySource(cell.DataValidationFormula ?? "") == DvListSourceKind.Inline
            ? DvListParser.ParseInline(cell.DataValidationFormula ?? "")
            : null;
}
