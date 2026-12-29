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
    /// <summary>The two formulas with relative references as distances from the cell; null when not available.</summary>
    public string? DvRelativeFormula { get; init; }

    /// <inheritdoc cref="DvRelativeFormula"/>
    public string? DvRelativeFormula2 { get; init; }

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
                ListItemsOf(cell, lists))
            {
                DvRelativeFormula = cell.DataValidationRelativeFormula,
                DvRelativeFormula2 = cell.DataValidationRelativeFormula2
            };

    /// <summary>The formats of a cell of which only the first one is known.</summary>
    public static IReadOnlyList<ExcelConditionalFormat> FirstFormat(
        string? type, string? op, string? value, string? value2)
        => type is null && op is null ? [] : [new ExcelConditionalFormat(type, op, value, value2)];

    public bool HasAny => DvType is not null || Formats.Count > 0;

    public string DvDisplay => DvDisplayFormatter.FormatFull(DvType, DvOperator, DvFormula, DvFormula2, ListItems);

    public string CfDisplay => CfDisplayFormatter.FormatAll(Formats);

    /// <summary>
    /// A formula that is the same relative to its cell is the same rule, although it reads differently one row
    /// further down.
    /// </summary>
    public static bool DvDiffers(CellRules? previous, CellRules? current)
    {
        var (p, c) = (previous ?? None, current ?? None);
        var (formula, otherFormula) = Comparable(p.DvFormula, p.DvRelativeFormula, c.DvFormula, c.DvRelativeFormula);
        var (formula2, otherFormula2) = Comparable(p.DvFormula2, p.DvRelativeFormula2, c.DvFormula2, c.DvRelativeFormula2);
        return DvComparer.IsDvChangedFull(
            p.DvType, p.DvOperator, formula, formula2, p.ListItems,
            c.DvType, c.DvOperator, otherFormula, otherFormula2, c.ListItems);
    }

    private static (string? Previous, string? Current) Comparable(
        string? previous, string? previousRelative, string? current, string? currentRelative)
        => previousRelative is not null && currentRelative is not null
            ? (previousRelative, currentRelative)
            : (previous, current);

    public static bool CfDiffers(CellRules? previous, CellRules? current)
        => CfComparer.IsCfChanged((previous ?? None).Formats, (current ?? None).Formats);

    /// <summary>
    /// Both rules in words. Two rules can read the same and still point at other cells, because Excel writes a
    /// formula as it reads in the first cell of its area; then the distances are added.
    /// </summary>
    public static (string Previous, string Current) DvDisplays(CellRules? previous, CellRules? current)
    {
        var (p, c) = (previous ?? None, current ?? None);
        return p.DvDisplay == c.DvDisplay && DvDiffers(p, c)
            ? ($"{p.DvDisplay} [{p.DvRelativeFormula}]", $"{c.DvDisplay} [{c.DvRelativeFormula}]")
            : (p.DvDisplay, c.DvDisplay);
    }

    /// <inheritdoc cref="DvDisplays"/>
    public static (string Previous, string Current) CfDisplays(CellRules? previous, CellRules? current)
    {
        static string Relative(CellRules rules) => string.Join("; ", rules.Formats
            .Select(f => f.RelativeValues?.Trim().Replace("\n", ", ")).Where(v => v is not null));
        var (p, c) = (previous ?? None, current ?? None);
        return p.CfDisplay == c.CfDisplay && CfDiffers(p, c)
            ? ($"{p.CfDisplay} [{Relative(p)}]", $"{c.CfDisplay} [{Relative(c)}]")
            : (p.CfDisplay, c.CfDisplay);
    }

    private static IReadOnlyList<string>? ListItemsOf(
        ExcelCellStructure cell, IReadOnlyDictionary<string, IReadOnlyList<string>>? lists)
        => lists is not null && cell.DataValidationFormula is { } source
           && string.Equals(cell.DataValidationType, "List", StringComparison.OrdinalIgnoreCase)
           && lists.TryGetValue(source, out var items)
            ? items
            : null;
}
