using ItrqTool.Domain;

namespace ItrqTool.Tasks.Shared;

/// <summary>Warnings of the injects about target cells that a merged area hides: only its first cell can be seen and filled.</summary>
public static class HiddenCellMessages
{
    public static string NotWritten(string where, ExcelCellStructure cell)
        => $"{where}: not written, because the merged area{Area(cell)} hides this cell{FirstCell(cell)}.";

    public static string RuleWithoutEffect(string where, ExcelCellStructure cell)
        => $"{where}: the data-validation rule has no effect, because the merged area{Area(cell)} hides {(where.Contains(':') ? "these cells" : "this cell")}{FirstCell(cell)}.";

    private static string Area(ExcelCellStructure cell) => cell.CoveringRange is { } range ? $" {range}" : "";

    private static string FirstCell(ExcelCellStructure cell)
        => cell.CoveringRange is { } range ? $"; use {range.Split(':')[0]}" : "";
}
