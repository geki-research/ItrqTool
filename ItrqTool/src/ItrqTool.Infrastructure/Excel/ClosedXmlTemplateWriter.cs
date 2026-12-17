using ClosedXML.Excel;
using ItrqTool.Domain;

namespace ItrqTool.Infrastructure.Excel;

public sealed class ClosedXmlTemplateWriter : IExcelTemplateWriter
{
    public void Populate(
        string templatePath,
        string sheetName,
        IReadOnlyList<CellWriteEntry> cells,
        string outputPath)
        => Write(templatePath, [new SheetWriteBatch(sheetName, cells)], outputPath, nameof(sheetName));

    public void PopulateSheets(
        string templatePath,
        IReadOnlyList<SheetWriteBatch> sheets,
        string outputPath)
        => Write(templatePath, sheets, outputPath, nameof(sheets));

    // Resolves every sheet before writing anything, so a missing sheet never leaves a partial output file.
    private static void Write(
        string templatePath,
        IReadOnlyList<SheetWriteBatch> sheets,
        string outputPath,
        string paramName)
    {
        using var workbook = RobustWorkbookLoader.Open(templatePath);

        var resolved = new List<(IXLWorksheet Worksheet, SheetWriteBatch Batch)>(sheets.Count);
        var missing = new List<string>();
        foreach (var batch in sheets)
        {
            if (workbook.TryGetWorksheet(batch.SheetName, out var worksheet))
                resolved.Add((worksheet, batch));
            else
                missing.Add(batch.SheetName);
        }

        if (missing.Count == 1)
            throw new ArgumentException(
                $"Worksheet '{missing[0]}' was not found in template '{templatePath}'.",
                paramName);
        if (missing.Count > 1)
            throw new ArgumentException(
                $"Worksheets {string.Join(", ", missing.Select(n => $"'{n}'"))} were not found in template '{templatePath}'.",
                paramName);

        foreach (var (worksheet, batch) in resolved)
        {
            foreach (var entry in batch.Cells)
            {
                var col  = entry.Column.ToUpperInvariant();
                var cell = worksheet.Cell($"{col}{entry.Row}");
                ExcelStyleHelper.WriteWithStylePreservation(worksheet, cell, col, entry.TypedValue ?? entry.Value);
            }
        }

        workbook.SaveAs(outputPath);
    }
}
