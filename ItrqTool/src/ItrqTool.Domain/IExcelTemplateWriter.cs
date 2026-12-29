namespace ItrqTool.Domain;

// Every method returns the cells of the workbook (all sheets) with two data-validation rules. The saved file keeps the
// rule Excel enforces and drops the other one, which never had an effect.
public interface IExcelTemplateWriter
{
    // Opens `templatePath`, writes each (Row, Column) → Value into `sheetName` preserving the cell's
    // effective formatting, and saves the result to `outputPath`. The template file is not modified in place.
    IReadOnlyList<OverlappingRule> Populate(
        string templatePath,
        string sheetName,
        IReadOnlyList<CellWriteEntry> cells,
        string outputPath);

    // Same as Populate, for several sheets of one template: opens it once, writes every batch, saves once.
    // Every named sheet is resolved before anything is written; if any is missing, one ArgumentException
    // names all of them and no output file is created.
    IReadOnlyList<OverlappingRule> PopulateSheets(
        string templatePath,
        IReadOnlyList<SheetWriteBatch> sheets,
        string outputPath);

    // Opens `templatePath`, sets or clears the data-validation rule of each range, and saves the result to
    // `outputPath`; cell values and formats are untouched. A rule replaces whatever rule the range had; a null
    // rule removes it. Only the named range changes — other cells of a larger existing rule keep that rule.
    // Every sheet is resolved first; if any is missing, one ArgumentException names all and nothing is saved.
    IReadOnlyList<OverlappingRule> ApplyValidationRules(
        string templatePath,
        IReadOnlyList<SheetRuleBatch> sheets,
        string outputPath);
}

public record CellWriteEntry(int Row, string Column, string Value, object? TypedValue = null);

public record SheetWriteBatch(string SheetName, IReadOnlyList<CellWriteEntry> Cells);

// A data-validation rule in the vocabulary of ExcelCellStructure: Type is the ClosedXML XLAllowedValues name
// (WholeNumber, Decimal, Date, Time, TextLength, List, Custom), Operator the XLOperator name (null for List and
// Custom), Formula Excel's formula1 (an inline list is quoted, e.g. "\"Yes,No\""), Formula2 the upper bound.
public record DvRuleSpec(string Type, string? Operator, string? Formula, string? Formula2);

// Range is an A1 cell or range on the batch's sheet; a null Rule clears the range's rule.
public record DvWriteEntry(string Range, DvRuleSpec? Rule);

public record SheetRuleBatch(string SheetName, IReadOnlyList<DvWriteEntry> Rules);
