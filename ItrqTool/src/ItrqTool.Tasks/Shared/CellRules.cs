using ItrqTool.Domain;

namespace ItrqTool.Tasks.Shared;

/// <summary>
/// The invisible part of a cell that the diffs compare: its data-validation rule (with the items behind a
/// dropdown reference, if they were read) and all its conditional formats.
/// </summary>
public sealed record CellRules(
    string? DvType,
    string? DvOperator,
    string? DvFormula,
    string? DvFormula2,
    IReadOnlyList<ExcelConditionalFormat> Formats,
    IReadOnlyList<string>? ListItems = null)
{
    public static readonly CellRules None = new(null, null, null, null, []);

    /// <summary>The rules of a cell. A cell covered by a merged cell has none: they have no effect there.</summary>
    /// <param name="cell">The cell as read from the workbook.</param>
    /// <param name="lists">Dropdown source → items, see <see cref="DiffSheetReader.ReadLists"/>.</param>
    public static CellRules Of(
        ExcelCellStructure cell, IReadOnlyDictionary<string, IReadOnlyList<string>>? lists = null)
        => cell.IsCoveredByMerge
            ? None
            : new CellRules(
                cell.DataValidationType, cell.DataValidationOperator,
                cell.DataValidationFormula, cell.DataValidationFormula2,
                cell.ConditionalFormats ?? FirstFormat(
                    cell.ConditionalFormattingType, cell.ConditionalFormattingOperator,
                    cell.ConditionalFormattingValue, cell.ConditionalFormattingValue2),
                ListItemsOf(cell, lists));

    /// <summary>The formats of a cell of which only the first one is known.</summary>
    public static IReadOnlyList<ExcelConditionalFormat> FirstFormat(
        string? type, string? op, string? value, string? value2)
        => type is null && op is null ? [] : [new ExcelConditionalFormat(type, op, value, value2)];

    public bool HasAny => DvType is not null || Formats.Count > 0;

    public string DvDisplay => DvDisplayFormatter.FormatFull(DvType, DvOperator, DvFormula, DvFormula2, ListItems);

    public string CfDisplay => CfDisplayFormatter.FormatAll(Formats);

    public static bool DvDiffers(CellRules? previous, CellRules? current)
    {
        var (p, c) = (previous ?? None, current ?? None);
        return DvComparer.IsDvChangedFull(
            p.DvType, p.DvOperator, p.DvFormula, p.DvFormula2, p.ListItems,
            c.DvType, c.DvOperator, c.DvFormula, c.DvFormula2, c.ListItems);
    }

    public static bool CfDiffers(CellRules? previous, CellRules? current)
        => CfComparer.IsCfChanged((previous ?? None).Formats, (current ?? None).Formats);

    private static IReadOnlyList<string>? ListItemsOf(
        ExcelCellStructure cell, IReadOnlyDictionary<string, IReadOnlyList<string>>? lists)
        => lists is not null && cell.DataValidationFormula is { } source
           && string.Equals(cell.DataValidationType, "List", StringComparison.OrdinalIgnoreCase)
           && lists.TryGetValue(source, out var items)
            ? items
            : null;
}
