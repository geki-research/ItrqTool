using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

/// <summary>A populated row below the agreement table's last row, with its populated cells.</summary>
public sealed record IsaRowOutsideTable(int Row, IReadOnlyList<string> Cells);

/// <summary>One workbook read with its structure file.</summary>
public sealed record IsaReadResult(
    IReadOnlyList<IsaRow> Rows,
    IReadOnlyList<IsaRowOutsideTable> RowsOutsideTable);

/// <summary>
/// Reads one "Information sharing agreements" workbook at the cells its structure file declares. A
/// single blank-safe <see cref="IExcelStructureReader.ReadCells"/> call fetches every table cell (name,
/// validation date, cessation date, scope) of rows firstRow..lastRow; the cells carry their data
/// validation. A List DV of a date column (the columns with a conformance check) that references cells or a
/// defined name is resolved with <see cref="DvRangeRefResolver"/>, unless <c>resolveLists</c> is false
/// (the previous response).
/// </summary>
/// <remarks>
/// With <c>scanBelowTable</c> (the current response) a second read (<see cref="IExcelStructureReader.ReadRows"/>)
/// lists every populated row below lastRow: content outside the declared table (conservative posture).
/// </remarks>
public static class IsaReader
{
    public static IsaReadResult Read(
        IExcelStructureReader reader, string path, IsaStructure structure, bool scanBelowTable,
        bool resolveLists = true)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(structure);

        var sheet = structure.SheetName!;
        var table = structure.Table!;
        var cols  = table.Columns!.Roles().Select(r => r.Spec!.Column!.ToUpperInvariant()).ToArray();
        int first = table.FirstRow!.Value, last = table.LastRow!.Value;

        var addresses = cols.Select(col => $"{col}{first}:{col}{last}").ToList();
        var raw = reader.ReadCells(path, sheet, addresses);
        OverlappingRuleCollector.Note(reader, path, sheet, raw);

        var cells = raw.Select(kv => ToCell(kv.Key, kv.Value)).ToList();
        // Only the lists the conformance checks use: the two date columns, and none of the previous response.
        var checkedCols = new[] { table.Columns.ValidationDate!.Column!, table.Columns.CessationDate!.Column! };
        bool ListUsed(IsaCell c) => resolveLists && checkedCols.Contains(c.Column, StringComparer.OrdinalIgnoreCase);
        cells = DvRangeRefResolver.Resolve(
                reader, path, sheet, cells,
                dvTypeSelector:            c => ListUsed(c) ? c.DvType : null,
                dvFormulaSelector:         c => c.DvFormula,
                currentListValuesSelector: c => c.DvListValues,
                stampListValues:           (c, values) => c with { DvListValues = values })
            .ToList();
        var byAddress = cells.ToDictionary(c => c.Address, StringComparer.OrdinalIgnoreCase);
        IsaCell CellAt(string col, int row) =>
            byAddress.TryGetValue($"{col}{row}", out var c) ? c : new IsaCell { Column = col, Row = row };

        var nameHeader = table.Columns.Name!.Header!;
        var rows = new List<IsaRow>();
        for (var row = first; row <= last; row++)
        {
            var rowCells = cols.Select(c => CellAt(c, row)).ToList();
            rows.Add(new IsaRow
            {
                RowNumber = row,
                Key       = $"row-{row}",
                Text      = nameHeader,
                IsUsed    = rowCells.Any(c => c.Text is not null),
                Cells     = rowCells.ToDictionary(c => c.Column, StringComparer.OrdinalIgnoreCase),
            });
        }

        var outside = scanBelowTable ? RowsBelow(reader, path, sheet, last) : [];
        return new IsaReadResult(rows, outside);
    }

    private static IReadOnlyList<IsaRowOutsideTable> RowsBelow(
        IExcelStructureReader reader, string path, string sheet, int lastRow) =>
        reader.ReadRows(path, sheet)
            .Where(r => r.RowNumber > lastRow)
            .Select(r => new IsaRowOutsideTable(r.RowNumber,
                r.CellsByColumn
                    .Where(kv => !string.IsNullOrWhiteSpace(kv.Value.TextValue))
                    .OrderBy(kv => kv.Key.Length).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Key}{r.RowNumber}")
                    .ToList()))
            .Where(r => r.Cells.Count > 0)
            .OrderBy(r => r.Row)
            .ToList();

    private static IsaCell ToCell(string address, ExcelCellStructure c)
    {
        var split = 0;
        while (split < address.Length && char.IsLetter(address[split])) split++;
        var dvType = c.DataValidationType;
        var dvFormula = c.DataValidationFormula;
        return new IsaCell
        {
            Column      = address[..split].ToUpperInvariant(),
            Row         = int.Parse(address[split..], System.Globalization.CultureInfo.InvariantCulture),
            Text        = string.IsNullOrWhiteSpace(c.TextValue) ? null : c.TextValue,
            NativeValue = c.NativeValue,
            DvType      = dvType,
            DvOperator  = c.DataValidationOperator,
            DvFormula   = dvFormula,
            DvFormula2  = c.DataValidationFormula2,
            DvListValues =
                string.Equals(dvType, "List", StringComparison.OrdinalIgnoreCase)
                && DvListParser.ClassifySource(dvFormula ?? "") == DvListSourceKind.Inline
                    ? DvListParser.ParseInline(dvFormula ?? "")
                    : null,
        };
    }
}
