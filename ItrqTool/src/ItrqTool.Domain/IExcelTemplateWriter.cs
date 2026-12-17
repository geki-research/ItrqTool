namespace ItrqTool.Domain;

public interface IExcelTemplateWriter
{
    // Opens `templatePath`, writes each (Row, Column) → Value into `sheetName` preserving the cell's
    // effective formatting, and saves the result to `outputPath`. The template file is not modified in place.
    void Populate(
        string templatePath,
        string sheetName,
        IReadOnlyList<CellWriteEntry> cells,
        string outputPath);

    // Same as Populate, for several sheets of one template: opens it once, writes every batch, saves once.
    // Every named sheet is resolved before anything is written; if any is missing, one ArgumentException
    // names all of them and no output file is created.
    void PopulateSheets(
        string templatePath,
        IReadOnlyList<SheetWriteBatch> sheets,
        string outputPath);
}

public record CellWriteEntry(int Row, string Column, string Value, object? TypedValue = null);

public record SheetWriteBatch(string SheetName, IReadOnlyList<CellWriteEntry> Cells);
