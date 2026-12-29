using ItrqTool.Domain;

namespace ItrqTool.Tasks.Shared;

/// <summary>Warnings of the injects about target cells that a merged area hides: only its first cell can be seen and filled.</summary>
public static class HiddenCellMessages
{
    public static string NotWritten(string where, ExcelCellStructure cell)
        => $"{where}: not written, because the merged area{Area(cell)} hides this cell{FirstCell(cell)}.";

    public static string RuleWithoutEffect(string where, IEnumerable<ExcelCellStructure> hiddenCells)
    {
        var cells = hiddenCells.ToList();
        var areas = cells.Select(c => c.CoveringRange).OfType<string>().Distinct().ToList();
        var these = cells.Count > 1 ? "these cells" : "this cell";
        return areas.Count > 1
            ? $"{where}: the data-validation rule has no effect, because the merged areas {string.Join(", ", areas)} hide {these}; " +
              $"use {string.Join(", ", areas.Select(a => a.Split(':')[0]))}."
            : $"{where}: the data-validation rule has no effect, because the merged area{Area(cells[0])} hides {these}{FirstCell(cells[0])}.";
    }

    private static string Area(ExcelCellStructure cell) => cell.CoveringRange is { } range ? $" {range}" : "";

    private static string FirstCell(ExcelCellStructure cell)
        => cell.CoveringRange is { } range ? $"; use {range.Split(':')[0]}" : "";
}
