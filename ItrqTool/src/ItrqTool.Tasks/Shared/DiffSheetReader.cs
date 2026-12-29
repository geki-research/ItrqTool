using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;

namespace ItrqTool.Tasks.Shared;

/// <summary>One year's sheet as a question diff reads it.</summary>
/// <param name="Label">"Previous" or "Current", for messages.</param>
/// <param name="QuestionRows">The rows the layout file declares as question rows.</param>
/// <param name="HeaderRows">The chapter and section header rows it declares.</param>
public sealed record DiffSheetSource(
    string Label, string Path, string SheetName, IDiffLayout Layout,
    IReadOnlyCollection<int> QuestionRows, IReadOnlyCollection<int> HeaderRows);

/// <summary>Reads the sheets of the question diffs, and finds what the comparison does not cover.</summary>
public static class DiffSheetReader
{
    // Widest block read cell by cell ("AZ"). Texts further right are still seen, and named columns are always read.
    private const int MaxBlockColumns = 52;

    /// <summary>
    /// The rows of the sheet, completed by the cells of the question area that hold no text but a rule: the
    /// row read leaves those out.
    /// </summary>
    public static IReadOnlyList<ExcelRowStructure> ReadRows(IExcelStructureReader reader, DiffSheetSource source)
    {
        var rows = reader.ReadRows(source.Path, source.SheetName);
        if (source.QuestionRows.Count == 0) return rows;

        int first = source.QuestionRows.Min(), last = source.QuestionRows.Max();
        var named = DiffLayoutFile.AllColumns(source.Layout);
        int width = rows.SelectMany(r => r.CellsByColumn.Keys).Concat(named).Select(ColumnIndex)
            .Concat(reader.GetRuleAreas(source.Path, source.SheetName)
                .Where(a => a.FirstRow <= last && a.LastRow >= first && a.FirstColumn <= MaxBlockColumns)
                .Select(a => Math.Min(a.LastColumn, MaxBlockColumns)))
            .Where(i => i <= MaxBlockColumns).DefaultIfEmpty(1).Max();
        var ranges = named.Where(c => ColumnIndex(c) > width).Select(c => $"{c}{first}:{c}{last}")
            .Prepend($"A{first}:{A1Address.ColumnLetters(width)}{last}").ToList();

        var byRow = rows.ToDictionary(r => r.RowNumber, r => new Dictionary<string, ExcelCellStructure>(r.CellsByColumn));
        foreach (var (address, cell) in reader.ReadCells(source.Path, source.SheetName, ranges))
        {
            if (!HasContent(cell) || !A1Address.TryParseCell(address, out var column, out _, out int rowNumber, out _))
                continue;
            if (!byRow.TryGetValue(rowNumber, out var cells))
                byRow[rowNumber] = cells = [];
            cells[column] = cell;
        }
        return byRow.OrderBy(r => r.Key).Select(r => new ExcelRowStructure(r.Key, r.Value)).ToList();
    }

    /// <summary>
    /// The items behind every dropdown reference in the named columns of the question rows, by reference.
    /// A reference whose items cannot be read is missing from the result and reported in
    /// <paramref name="warnings"/>; for it only the reference itself is compared.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadLists(
        IExcelStructureReader reader, DiffSheetSource source, IReadOnlyList<ExcelRowStructure> rows,
        ICollection<string> warnings)
    {
        var named = DiffLayoutFile.AllColumns(source.Layout);
        return ReadLists(reader, source.Label + " workbook", source.Path, source.SheetName,
            rows.Where(r => source.QuestionRows.Contains(r.RowNumber))
                .SelectMany(r => r.CellsByColumn.Where(c => named.Contains(c.Key)).Select(c => c.Value)),
            warnings);
    }

    /// <summary>Warns about question cells with two data-validation rules; the comparison uses the enforced one.</summary>
    public static IEnumerable<string> FindOverlappingRules(DiffSheetSource source, IReadOnlyList<ExcelRowStructure> rows)
        => FindOverlappingRules($"{source.Label} workbook ({Path.GetFileName(source.Path)})", source.SheetName,
            rows.Where(r => source.QuestionRows.Contains(r.RowNumber))
                .SelectMany(r => r.CellsByColumn.Select(c => KeyValuePair.Create($"{c.Key}{r.RowNumber}", c.Value))));

    public static IEnumerable<string> FindOverlappingRules(
        string workbook, string sheetName, IEnumerable<KeyValuePair<string, ExcelCellStructure>> cells)
        => OverlappingRuleMessages.FromCells(sheetName, cells).Select(r => OverlappingRuleMessages.Describe(workbook, r));

    /// <summary>The items behind every dropdown reference in the given cells of one sheet.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadLists(
        IExcelStructureReader reader, string label, string path, string sheetName,
        IEnumerable<ExcelCellStructure> cells, ICollection<string> warnings)
    {
        var sources = cells
            .Where(c => !c.IsCoveredByMerge
                        && string.Equals(c.DataValidationType, "List", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrEmpty(c.DataValidationFormula)
                        && DropdownSource.KindOf(c.DataValidationFormula) != DropdownSourceKind.Inline)
            .Select(c => c.DataValidationFormula!)
            .Distinct(StringComparer.Ordinal);

        var lists = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var source in sources)
            if (ReadItems(reader, path, sheetName, source) is { } items)
                lists[source] = items;
            else
                warnings.Add($"{label}, sheet '{sheetName}': the items of the dropdown source '{source}' " +
                             "could not be read, so only the reference itself was compared.");
        return lists;
    }

    // The items as written, because texts are compared exactly. Null: a formula, a broken reference, all blank.
    private static IReadOnlyList<string>? ReadItems(
        IExcelStructureReader reader, string path, string sheetName, string source)
    {
        try
        {
            IEnumerable<string?>? items = null;
            switch (DropdownSource.KindOf(source))
            {
                case DropdownSourceKind.Range:
                    var (sheet, range) = DvRangeRefResolver.ParseRangeRefFormula(source, sheetName);
                    items = reader.ReadCells(path, sheet, [range]).Values.Select(c => c.TextValue);
                    break;
                case DropdownSourceKind.Name:
                    items = reader.ReadDefinedNameTexts(path, sheetName, source.Trim().TrimStart('=').Trim());
                    break;
            }
            var texts = items?.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).ToList();
            return texts is { Count: > 0 } ? texts : null;
        }
        catch (Exception ex) when (!DvRangeRefResolver.IsFileAccessOrCancellation(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// What the comparison does not cover, one text per workbook: rows with text or a rule outside the
    /// sections, texts next to a header, and columns with content that the layout file does not name; plus
    /// sheets that only one workbook has. The user wants to know that something is there, not what (user decision 2026-12-29).
    /// </summary>
    public static IReadOnlyList<string> FindUncovered(
        IExcelStructureReader reader,
        DiffSheetSource previous, IReadOnlyList<ExcelRowStructure> previousRows,
        DiffSheetSource current, IReadOnlyList<ExcelRowStructure> currentRows)
    {
        var notices = new List<string>();
        foreach (var (source, rows) in new[] { (previous, previousRows), (current, currentRows) })
        {
            var parts = new List<string>();
            var ruleAreas = reader.GetRuleAreas(source.Path, source.SheetName);
            var outside = rows
                .Where(r => !source.QuestionRows.Contains(r.RowNumber) && !source.HeaderRows.Contains(r.RowNumber)
                            && r.CellsByColumn.Values.Any(c => !string.IsNullOrWhiteSpace(c.TextValue)))
                .Select(r => r.RowNumber).ToList();
            if (outside.Count > 0)
                parts.Add($"content outside the sections (row {RowList(outside)})");

            var covered = source.QuestionRows.Concat(source.HeaderRows).Concat(outside).ToHashSet();
            var ruleRows = RowsOutside(ruleAreas, covered);
            if (ruleRows.Count > 0)
                parts.Add($"rules outside the sections (row {string.Join(", ", ruleRows)})");

            var textColumn = source.Layout.OwnColumns.First(c => c.Field == "textColumn").Column;
            var besideHeaders = rows
                .Where(r => source.HeaderRows.Contains(r.RowNumber)
                            && r.CellsByColumn.Any(c => !string.Equals(c.Key, textColumn, StringComparison.OrdinalIgnoreCase)
                                                        && !string.IsNullOrWhiteSpace(c.Value.TextValue)))
                .Select(r => r.RowNumber).ToList();
            if (besideHeaders.Count > 0)
                parts.Add($"texts next to a section or chapter name (row {RowList(besideHeaders)})");

            var named = DiffLayoutFile.AllColumns(source.Layout);
            var unnamed = rows.Where(r => source.QuestionRows.Contains(r.RowNumber))
                .SelectMany(r => r.CellsByColumn).Where(c => !named.Contains(c.Key) && HasContent(c.Value))
                .Select(c => c.Key).Distinct().OrderBy(ColumnIndex).ToList();
            // Further right the cells are not read one by one.
            if (ruleAreas.Where(a => source.QuestionRows.Any(r => r >= a.FirstRow && r <= a.LastRow))
                .Any(a => Enumerable.Range(MaxBlockColumns + 1, Math.Max(0, a.LastColumn - MaxBlockColumns))
                    .Any(c => c >= a.FirstColumn && !named.Contains(A1Address.ColumnLetters(c)))))
                unnamed.Add($"right of {A1Address.ColumnLetters(MaxBlockColumns)}");
            if (unnamed.Count > 0)
                parts.Add($"content or rules in columns the layout file does not name (column {string.Join(", ", unnamed)})");

            if (parts.Count > 0)
                notices.Add($"{source.Label} workbook, sheet '{source.SheetName}': not compared: {string.Join("; ", parts)}.");
        }

        var previousSheets = reader.GetWorksheetNames(previous.Path);
        var currentSheets = reader.GetWorksheetNames(current.Path);
        AddSheets("previous", previousSheets.Except(currentSheets), previous.SheetName);
        AddSheets("current", currentSheets.Except(previousSheets), current.SheetName);
        return notices;

        void AddSheets(string year, IEnumerable<string> names, string compared)
        {
            var only = names.Where(n => !string.Equals(n, compared, StringComparison.OrdinalIgnoreCase)).ToList();
            if (only.Count > 0)
                notices.Add($"Sheets that only the {year} workbook has: {string.Join(", ", only.Select(n => $"'{n}'"))}.");
        }
    }

    /// <summary>
    /// Pairs the additional columns of the two years by name. A name that only one layout file has is reported
    /// once and not compared.
    /// </summary>
    /// <returns>The shared names; use them with either layout.</returns>
    public static IReadOnlyList<string> PairAdditionalColumns(
        IDiffLayout previous, IDiffLayout current, ICollection<string> notices)
    {
        AddUnpaired("previous", previous.AdditionalColumns, current.AdditionalColumns);
        AddUnpaired("current", current.AdditionalColumns, previous.AdditionalColumns);
        return previous.AdditionalColumns.Keys
            .Where(name => ColumnOf(current, name) is not null).ToList();

        void AddUnpaired(string year, IReadOnlyDictionary<string, string> these, IReadOnlyDictionary<string, string> others)
        {
            var only = these.Where(c => !others.Keys.Contains(c.Key, StringComparer.OrdinalIgnoreCase)).ToList();
            if (only.Count > 0)
                notices.Add($"Columns that only the {year} layout file names, not compared: " +
                            $"{string.Join(", ", only.Select(c => $"{c.Key} ({c.Value.ToUpperInvariant()})"))}.");
        }
    }

    /// <summary>The cells of one row in the paired additional columns.</summary>
    public static IEnumerable<DiffCell> AdditionalCells(
        IDiffLayout layout, IReadOnlyList<string> pairedNames, int rowOffset, ExcelRowStructure row,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? lists)
        => pairedNames
            .Select(name => DiffCells.From(name, rowOffset, ColumnOf(layout, name)!, row, lists))
            .OfType<DiffCell>();

    private static string? ColumnOf(IDiffLayout layout, string name)
        => layout.AdditionalColumns
            .Where(c => string.Equals(c.Key, name, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Value.ToUpperInvariant()).FirstOrDefault();

    private static bool HasContent(ExcelCellStructure cell)
        => !string.IsNullOrWhiteSpace(cell.TextValue) || CellRules.Of(cell).HasAny;

    // Rows with a rule that are none of the given rows, as "57-200". An area can span a million rows, so the
    // gaps between the given rows are looked at, not every row.
    private static IReadOnlyList<string> RowsOutside(IReadOnlyList<ExcelRuleArea> areas, IReadOnlySet<int> rows)
    {
        var gaps = new List<(int First, int Last)>();
        int next = 1;
        foreach (int row in rows.Order().Append(int.MaxValue))
        {
            if (row > next) gaps.Add((next, row - 1));
            next = row + 1;
            if (row == int.MaxValue) break;
        }
        return gaps
            .Select(g => (g, Hits: areas.Where(a => a.FirstRow <= g.Last && a.LastRow >= g.First).ToList()))
            .Where(x => x.Hits.Count > 0)
            .Select(x => (First: Math.Max(x.g.First, x.Hits.Min(a => a.FirstRow)),
                          Last: Math.Min(x.g.Last, x.Hits.Max(a => a.LastRow))))
            .Select(r => r.First == r.Last ? $"{r.First}" : $"{r.First}-{r.Last}").ToList();
    }

    // "2, 11-12, 30"
    private static string RowList(IReadOnlyList<int> rows)
    {
        var parts = new List<string>();
        for (int i = 0; i < rows.Count;)
        {
            int j = i;
            while (j + 1 < rows.Count && rows[j + 1] == rows[j] + 1) j++;
            parts.Add(i == j ? $"{rows[i]}" : $"{rows[i]}-{rows[j]}");
            i = j + 1;
        }
        return string.Join(", ", parts);
    }

    private static int ColumnIndex(string letters)
        => A1Address.TryParseCell(letters + "1", out _, out int index, out _, out _) ? index : int.MaxValue;
}
