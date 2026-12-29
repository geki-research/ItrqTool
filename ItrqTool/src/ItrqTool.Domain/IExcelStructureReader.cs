namespace ItrqTool.Domain;

/// <summary>
/// Reads raw cell content and Excel structural metadata (data
/// validation type, conditional formatting operator) that
/// IExcelReader does not expose.
/// </summary>
public interface IExcelStructureReader
{
    /// <summary>
    /// Returns one ExcelRowStructure per non-empty row in the
    /// sheet, in ascending row-number order.
    /// </summary>
    IReadOnlyList<ExcelRowStructure> ReadRows(string filePath, string sheetName);

    /// <summary>
    /// Reads every cell at the given A1 ranges, including blank cells and cells that
    /// carry only data-validation or conditional-formatting (which ReadRows omits).
    /// Key = uppercase A1 address (e.g. "B5"). One entry per distinct address.
    /// </summary>
    IReadOnlyDictionary<string, ExcelCellStructure> ReadCells(
        string filePath, string sheetName, IReadOnlyList<string> a1Ranges);

    /// <summary>
    /// Resolves a defined-name (named-range) List DV source to its backing-cell text values.
    /// Looks up <paramref name="name"/> in worksheet(<paramref name="sheetName"/>) scope first
    /// (a worksheet-scoped name shadows a workbook-scoped one), then workbook scope. Returns the
    /// non-blank, trimmed cell texts; null if the name is absent in both scopes or resolves to an
    /// all-blank range (→ DV-conformance treats the List as NotCheckable, never a false positive).
    /// </summary>
    IReadOnlyList<string>? ResolveDefinedNameValues(string filePath, string sheetName, string name);

    /// <summary>
    /// Like <see cref="ResolveDefinedNameValues"/>, but with the cell texts as written (not trimmed), for
    /// comparing them between two workbooks.
    /// </summary>
    IReadOnlyList<string>? ReadDefinedNameTexts(string filePath, string sheetName, string name)
        => ResolveDefinedNameValues(filePath, sheetName, name);

    /// <summary>
    /// The areas of the sheet that carry a data-validation or conditional-formatting rule, also where the
    /// cells are blank. They can overlap and can span whole rows or columns.
    /// </summary>
    IReadOnlyList<ExcelRuleArea> GetRuleAreas(string filePath, string sheetName) => [];

    /// <summary>
    /// The cells in the given rows with two different data-validation rules, also blank ones, by address (see
    /// <see cref="ExcelCellStructure.IgnoredDataValidation"/>).
    /// </summary>
    IReadOnlyDictionary<string, ExcelCellStructure> ReadOverlappingRuleCells(
        string filePath, string sheetName, IReadOnlyList<(int First, int Last)> rows)
        => new Dictionary<string, ExcelCellStructure>();

    /// <summary>
    /// Returns the exact worksheet names present in the workbook, in workbook tab order.
    /// Diagnostic-only: surfaces available sheet names for logging (e.g. when a configured
    /// sheet name does not match). Does not affect ReadRows/ReadCells matching semantics.
    /// </summary>
    IReadOnlyList<string> GetWorksheetNames(string filePath);
}

public record ExcelRowStructure(
    int RowNumber,
    // Key = uppercase column letter, e.g. "C", "D"
    IReadOnlyDictionary<string, ExcelCellStructure> CellsByColumn,
    // The row's cells with two different data-validation rules, blank ones included, by address; null: there are none.
    IReadOnlyDictionary<string, ExcelCellStructure>? OverlappingRuleCells = null
);

public record ExcelCellStructure(
    string? TextValue,
    // Name of the ClosedXML XLAllowedValues enum value,
    // or null if no data validation is applied to this cell.
    string? DataValidationType,
    // Raw formula string from the DV rule (dv.Value from ClosedXML).
    // Inline lists: e.g. "\"Yes,No,N/A\"". Range refs: e.g. "Sheet!$A$1:$A$5".
    // Null if no DV rule applies.
    string? DataValidationFormula,
    // Name of the ClosedXML XLConditionalFormattingOperatorValues
    // enum value for the first matching conditional format,
    // or null if no conditional format applies.
    string? ConditionalFormattingOperator,
    // DV operator (dv.Operator.ToString()); null for List/Custom/AnyValue types
    // (ClosedXML reports a meaningless Between sentinel for those).
    string? DataValidationOperator = null,
    // Upper-bound DV formula (dv.MaxValue); null when empty (i.e. single-value operators).
    string? DataValidationFormula2 = null,
    // CF type (cf.ConditionalFormatType.ToString()); null when no CF applies.
    string? ConditionalFormattingType = null,
    // First CF comparison value; null when no CF or no value.
    string? ConditionalFormattingValue = null,
    // Second CF comparison value (Between/NotBetween); null otherwise.
    string? ConditionalFormattingValue2 = null,
    // Cell's locale-safe native CLR value (double for numeric, string for text, DateTime, bool, null for blank/error).
    // Payload for typed inject writes.
    object? NativeValue = null,
    // Every conditional format that applies to the cell, in priority order; the ConditionalFormatting*
    // members above describe the first one only. Null when the reader found none.
    IReadOnlyList<ExcelConditionalFormat>? ConditionalFormats = null,
    // True when a merged cell above or to the left covers this cell: nobody can see or fill it, so a rule
    // left on it has no effect.
    bool IsCoveredByMerge = false,
    // Rows of the merged range whose first cell this is; 1 for every other cell.
    int MergedRowCount = 1,
    // DataValidationFormula and DataValidationFormula2 with the relative references written as distances from
    // the cell ("R[0]C[-1]"), so that the same rule reads the same wherever it stands. Null: not available.
    string? DataValidationRelativeFormula = null,
    string? DataValidationRelativeFormula2 = null,
    // A second, different data-validation rule on the cell. Excel enforces the one that comes first in the file (the
    // DataValidation* members above) and ignores this one. Null: there is none.
    DvRuleSpec? IgnoredDataValidation = null,
    // The merged area that hides the cell ("G2:G4"); null unless IsCoveredByMerge.
    string? CoveringRange = null
);

/// <summary>A rectangle of cells that a rule applies to (1-based, inclusive).</summary>
public sealed record ExcelRuleArea(int FirstRow, int LastRow, int FirstColumn, int LastColumn);

/// <summary>
/// One conditional format of a cell: the ClosedXML names of its type and operator (the operator is
/// meaningful for type "CellIs" only) and its comparison values.
/// </summary>
public sealed record ExcelConditionalFormat(string? Type, string? Operator, string? Value, string? Value2)
{
    /// <summary>
    /// <see cref="Value"/> and <see cref="Value2"/> with the relative references written as distances from the
    /// cell, for formulas; null when not available.
    /// </summary>
    public string? RelativeValues { get; init; }

    /// <summary>
    /// The condition of the types that two values do not describe (colour scale, data bar, icon set, top/bottom,
    /// time period), in words; null for the others.
    /// </summary>
    public string? Details { get; init; }
}
