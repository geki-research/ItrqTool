using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

/// <summary>
/// A configured label cell (field or totals label) that does not show the configured label.
/// <see cref="ActualLabel"/> is null for an empty cell.
/// </summary>
public sealed record GclLabelMismatch(string Cell, string ExpectedLabel, string? ActualLabel);

/// <summary>A populated row below the incident table's last row, with its populated cells.</summary>
public sealed record GclRowOutsideTable(int Row, IReadOnlyList<string> Cells);

/// <summary>One workbook read with its structure file.</summary>
public sealed record GclReadResult(
    IReadOnlyList<GclRow> Rows,
    IReadOnlyList<GclLabelMismatch> LabelMismatches,
    IReadOnlyList<GclRowOutsideTable> RowsOutsideTable);

/// <summary>
/// Reads one "Gross costs and losses" workbook at the cells its structure file declares. A single
/// blank-safe <see cref="IExcelStructureReader.ReadCells"/> call fetches the field labels and values,
/// the totals label and totals (v01: in the amount columns on the totals row; v02: at their configured
/// cells), and every table cell of the version's columns (v01: number, date, reference, gross costs,
/// recoveries; v02 adds the authority's reference and the entity codes) of rows firstRow..lastRow; the
/// cells carry their data validation. A List DV of
/// a field value or a submission date (the cells with a conformance check) that references cells or a
/// defined name is resolved with <see cref="DvRangeRefResolver"/>.
/// </summary>
/// <remarks>
/// With <c>scanBelowTable</c> (the current response) a second read (<see cref="IExcelStructureReader.ReadRows"/>)
/// lists every populated row below lastRow: content outside the declared table (conservative posture).
/// An EMPTY label cell is a mismatch, like a wrong label.
/// </remarks>
public static class GclReader
{
    public const string TotalsRole = "totals";
    public const string IncidentRole = "incident";

    public static GclReadResult Read(
        IExcelStructureReader reader, string path, GclStructure structure, bool scanBelowTable)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(structure);

        var sheet  = structure.SheetName!;
        var f      = structure.Fields!;
        var labelCol = f.LabelColumn!.ToUpperInvariant();
        var valueCol = f.ValueColumn!.ToUpperInvariant();
        var totals = structure.Totals!;
        var table  = structure.Table!;
        var t      = table.Columns!;
        var numberCol = t.Number!.Column!.ToUpperInvariant();
        var dataCols  = structure.DataColumns();
        var grossCell = structure.TotalsGrossCell();
        var recovCell = structure.TotalsRecoveriesCell();
        int first = table.FirstRow!.Value, last = table.LastRow!.Value;

        // The checked fields: every field but comments (gated by its label only).
        var checkedFields = f.Roles().Where(r => r.Role != "comments").ToList();

        var addresses = new List<string>();
        foreach (var (_, spec) in f.Roles())
            addresses.Add($"{labelCol}{spec!.Row}");
        foreach (var (_, spec) in checkedFields)
            addresses.Add($"{valueCol}{spec!.Row}");
        addresses.Add($"{totals.LabelColumn!.ToUpperInvariant()}{totals.Row}");
        addresses.Add($"{grossCell.Column}{grossCell.Row}");
        addresses.Add($"{recovCell.Column}{recovCell.Row}");
        foreach (var col in dataCols.Prepend(numberCol))
            addresses.Add($"{col}{first}:{col}{last}");

        var raw = reader.ReadCells(path, sheet, addresses);
        OverlappingRuleCollector.Note(reader, path, sheet, raw);

        // Every read cell as a GclCell; List DVs resolved once.
        var cells = raw
            .Select(kv => ToCell(kv.Key, kv.Value))
            .ToList();
        // Only the lists the conformance checks use: the field values and the submission date.
        var dateCol = t.SubmissionDate!.Column!.ToUpperInvariant();
        var fieldRows = checkedFields.Select(r => r.Spec!.Row!.Value).ToHashSet();
        bool ListUsed(GclCell c) =>
            (c.Column == valueCol && fieldRows.Contains(c.Row)) || (c.Column == dateCol && c.Row >= first && c.Row <= last);
        cells = DvRangeRefResolver.Resolve(
                reader, path, sheet, cells,
                dvTypeSelector:            c => ListUsed(c) ? c.DvType : null,
                dvFormulaSelector:         c => c.DvFormula,
                currentListValuesSelector: c => c.DvListValues,
                stampListValues:           (c, values) => c with { DvListValues = values })
            .ToList();
        var byAddress = cells.ToDictionary(c => c.Address, StringComparer.OrdinalIgnoreCase);
        GclCell CellAt(string col, int row) =>
            byAddress.TryGetValue($"{col}{row}", out var c) ? c : new GclCell { Column = col, Row = row };

        var mismatches = new List<GclLabelMismatch>();
        void CheckLabel(string col, int row, string expected)
        {
            var actual = CellAt(col, row).Text;
            if (!string.Equals(actual?.Trim(), expected, StringComparison.Ordinal))
                mismatches.Add(new GclLabelMismatch($"{col}{row}", expected, actual));
        }

        var rows = new List<GclRow>();
        foreach (var (role, spec) in f.Roles())
        {
            CheckLabel(labelCol, spec!.Row!.Value, spec.Label!);
            if (role == "comments")
                continue;
            var row = spec.Row.Value;
            rows.Add(new GclRow
            {
                Kind      = GclRowKind.Field,
                Role      = role,
                RowNumber = row,
                Key       = $"{valueCol}{row}",
                Text      = spec.Label!,
                Cells     = Cells(CellAt(valueCol, row)),
            });
        }

        var totalsRow = totals.Row!.Value;
        CheckLabel(totals.LabelColumn!.ToUpperInvariant(), totalsRow, totals.Label!);
        rows.Add(new GclRow
        {
            Kind      = GclRowKind.Totals,
            Role      = TotalsRole,
            RowNumber = totalsRow,
            Key       = TotalsRole,
            Text      = totals.Label!,
            // Keyed by column: the two totals sit in different columns (structure rule); each cell
            // keeps its own row, which the checks address.
            Cells     = Cells(CellAt(grossCell.Column, grossCell.Row), CellAt(recovCell.Column, recovCell.Row)),
        });

        for (var row = first; row <= last; row++)
        {
            var number = CellAt(numberCol, row);
            var data = dataCols.Select(c => CellAt(c, row)).ToList();
            rows.Add(new GclRow
            {
                Kind      = GclRowKind.Incident,
                Role      = IncidentRole,
                RowNumber = row,
                Key       = $"row-{row}",
                Text      = t.Number.Header!,
                Number    = number.Text,
                IsUsed    = data.Any(c => c.Text is not null),
                Cells     = Cells([number, .. data]),
            });
        }

        var outside = scanBelowTable ? RowsBelow(reader, path, sheet, last) : [];
        return new GclReadResult(rows, mismatches, outside);
    }

    private static IReadOnlyList<GclRowOutsideTable> RowsBelow(
        IExcelStructureReader reader, string path, string sheet, int lastRow) =>
        reader.ReadRows(path, sheet)
            .Where(r => r.RowNumber > lastRow)
            .Select(r => new GclRowOutsideTable(r.RowNumber,
                r.CellsByColumn
                    .Where(kv => !string.IsNullOrWhiteSpace(kv.Value.TextValue))
                    .OrderBy(kv => kv.Key.Length).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => $"{kv.Key}{r.RowNumber}")
                    .ToList()))
            .Where(r => r.Cells.Count > 0)
            .OrderBy(r => r.Row)
            .ToList();

    private static IReadOnlyDictionary<string, GclCell> Cells(params GclCell[] cells) =>
        cells.ToDictionary(c => c.Column, StringComparer.OrdinalIgnoreCase);

    private static GclCell ToCell(string address, ExcelCellStructure c)
    {
        var split = 0;
        while (split < address.Length && char.IsLetter(address[split])) split++;
        var dvType = c.DataValidationType;
        var dvFormula = c.DataValidationFormula;
        return new GclCell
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
