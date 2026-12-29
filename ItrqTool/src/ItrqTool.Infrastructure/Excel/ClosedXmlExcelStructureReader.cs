using ClosedXML.Excel;
using ClosedXML.Parser;
using Microsoft.Extensions.Logging;
using ItrqTool.Domain;
using ItrqTool.Infrastructure.Excel;

namespace ItrqTool.Infrastructure;

public sealed class ClosedXmlExcelStructureReader : IExcelStructureReader
{
    private readonly ILogger<ClosedXmlExcelStructureReader> _logger;

    public ClosedXmlExcelStructureReader(ILogger<ClosedXmlExcelStructureReader> logger)
        => _logger = logger;

    public IReadOnlyList<ExcelRowStructure> ReadRows(string filePath, string sheetName)
    {
        using var workbook = RobustWorkbookLoader.Open(filePath);
        if (!workbook.TryGetWorksheet(sheetName, out var worksheet))
            throw new ArgumentException(
                $"Worksheet '{sheetName}' was not found in '{filePath}'. " +
                $"Available sheets: {string.Join(", ", workbook.Worksheets.Select(w => $"'{w.Name}'"))}.",
                nameof(sheetName));
        var result = new List<ExcelRowStructure>();
        var overlaps = FindOverlaps(worksheet);

        foreach (var row in worksheet.RowsUsed())
        {
            var cellsByColumn = new Dictionary<string, ExcelCellStructure>();
            bool hasContent = false;

            foreach (var cell in row.CellsUsed())
            {
                var colLetter = cell.Address.ColumnLetter.ToUpperInvariant();
                var cellStructure = BuildCellStructure(worksheet, cell, overlaps);
                if (!string.IsNullOrWhiteSpace(cellStructure.TextValue))
                    hasContent = true;
                cellsByColumn[colLetter] = cellStructure;
            }

            if (hasContent)
                result.Add(new ExcelRowStructure(row.RowNumber(), cellsByColumn));
        }

        if (overlaps.Count == 0) return result;
        return result.Select(row => CellsWithTwoRules(worksheet, overlaps, [(row.RowNumber, row.RowNumber)]) is { Count: > 0 } cells
            ? row with { OverlappingRuleCells = cells } : row).ToList();
    }

    public IReadOnlyDictionary<string, ExcelCellStructure> ReadCells(
        string filePath, string sheetName, IReadOnlyList<string> a1Ranges)
    {
        using var workbook = RobustWorkbookLoader.Open(filePath);
        if (!workbook.TryGetWorksheet(sheetName, out var worksheet))
            throw new ArgumentException(
                $"Worksheet '{sheetName}' was not found in '{filePath}'. " +
                $"Available sheets: {string.Join(", ", workbook.Worksheets.Select(w => $"'{w.Name}'"))}.",
                nameof(sheetName));
        var result = new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase);
        var overlaps = FindOverlaps(worksheet);

        foreach (var a1 in a1Ranges)
        {
            var range = worksheet.Range(a1);
            foreach (var cell in range.Cells()) // .Cells() = ALL addresses incl. blanks — NOT CellsUsed()
            {
                var address = $"{cell.Address.ColumnLetter.ToUpperInvariant()}{cell.Address.RowNumber}";
                result[address] = BuildCellStructure(worksheet, cell, overlaps); // overlap dedupe: last-write-wins, same data
            }
        }
        return result;
    }

    public IReadOnlyList<string>? ResolveDefinedNameValues(string filePath, string sheetName, string name)
        => ReadDefinedNameTexts(filePath, sheetName, name)?.Select(t => t.Trim()).ToList();

    public IReadOnlyList<string>? ReadDefinedNameTexts(string filePath, string sheetName, string name)
    {
        using var workbook = RobustWorkbookLoader.Open(filePath);

        IXLDefinedName? nr = null;
        // Worksheet-scoped name on the DV cell's own sheet shadows a workbook-scoped name.
        if (workbook.TryGetWorksheet(sheetName, out var ws)
            && ws.DefinedNames.TryGetValue(name, out var wsNr))
            nr = wsNr;
        else if (workbook.DefinedNames.TryGetValue(name, out var wbNr))
            nr = wbNr;

        if (nr is null) return null;                  // absent → NotCheckable

        var values = nr.Ranges
            .SelectMany(r => r.Cells())
            .Select(c => c.GetString())
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToList();

        return values.Count == 0 ? null : values;     // all-blank → NotCheckable
    }

    public IReadOnlyList<ExcelRuleArea> GetRuleAreas(string filePath, string sheetName)
    {
        using var workbook = RobustWorkbookLoader.Open(filePath);
        if (!workbook.TryGetWorksheet(sheetName, out var worksheet)) return [];
        return worksheet.DataValidations.SelectMany(dv => dv.Ranges)
            .Concat(worksheet.ConditionalFormats.SelectMany(cf => cf.Ranges))
            .Select(r => r.RangeAddress)
            .Where(a => a.IsValid)
            .Select(a => new ExcelRuleArea(
                a.FirstAddress.RowNumber, a.LastAddress.RowNumber, a.FirstAddress.ColumnNumber, a.LastAddress.ColumnNumber))
            .Distinct().ToList();
    }

    public IReadOnlyList<string> GetWorksheetNames(string filePath)
    {
        using var workbook = RobustWorkbookLoader.Open(filePath);
        return workbook.Worksheets.Select(w => w.Name).ToList();
    }

    public IReadOnlyDictionary<string, ExcelCellStructure> ReadOverlappingRuleCells(
        string filePath, string sheetName, IReadOnlyList<(int First, int Last)> rows)
    {
        using var workbook = RobustWorkbookLoader.Open(filePath);
        return workbook.TryGetWorksheet(sheetName, out var worksheet)
            ? CellsWithTwoRules(worksheet, FindOverlaps(worksheet), rows)
            : new Dictionary<string, ExcelCellStructure>();
    }

    private Dictionary<string, ExcelCellStructure> CellsWithTwoRules(
        IXLWorksheet worksheet, IReadOnlyList<OverlappingRules.Overlap> overlaps, IReadOnlyList<(int First, int Last)> rows)
    {
        var cells = new Dictionary<string, ExcelCellStructure>(StringComparer.OrdinalIgnoreCase);
        if (overlaps.Count == 0) return cells;
        // Two rules for whole rows would otherwise give all 16,384 columns.
        var lastUsed = worksheet.LastColumnUsed()?.ColumnNumber() ?? 1;
        foreach (var (area, _, _) in overlaps)
            foreach (var (first, last) in rows)
                for (var row = Math.Max(first, area.Row1); row <= Math.Min(last, area.Row2); row++)
                    for (var col = area.Col1; col <= Math.Min(area.Col2, Math.Max(lastUsed, area.Col1 + 50)); col++)
                    {
                        var cell = worksheet.Cell(row, col);
                        cells[cell.Address.ToString()!] = BuildCellStructure(worksheet, cell, overlaps);
                    }
        return cells;
    }

    private IReadOnlyList<OverlappingRules.Overlap> FindOverlaps(IXLWorksheet worksheet)
    {
        try
        {
            return OverlappingRules.Find(worksheet);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not look for cells with two data-validation rules on '{Sheet}'", worksheet.Name);
            return [];
        }
    }

    private ExcelCellStructure BuildCellStructure(
        IXLWorksheet worksheet, IXLCell cell, IReadOnlyList<OverlappingRules.Overlap> overlaps)
    {
        var textValue = cell.GetString();

        string? dvType = null;
        string? dvFormula = null;
        string? dvOperator = null;
        string? dvFormula2 = null;
        string? dvRelative = null;
        string? dvRelative2 = null;
        try
        {
            foreach (var dv in worksheet.DataValidations)
            {
                foreach (var range in dv.Ranges)
                {
                    if (range.Contains(cell))
                    {
                        dvType = dv.AllowedValues.ToString();
                        dvFormula = dv.Value;
                        dvOperator = dv.AllowedValues is XLAllowedValues.List
                                                        or XLAllowedValues.Custom
                                                        or XLAllowedValues.AnyValue
                            ? null
                            : dv.Operator.ToString();
                        dvFormula2 = string.IsNullOrEmpty(dv.MaxValue) ? null : dv.MaxValue;
                        dvRelative = ToRelative(dvFormula, dv.Ranges);
                        dvRelative2 = ToRelative(dvFormula2, dv.Ranges);
                        goto dvFound;
                    }
                }
            }
            dvFound:;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Could not read data validation for cell {Address}", cell.Address);
        }

        var formats = new List<ExcelConditionalFormat>();
        try
        {
            // ClosedXML keeps the conditional formats of a sheet in priority order.
            foreach (var cf in worksheet.ConditionalFormats)
                if (cf.Ranges.Any(range => range.Contains(cell)))
                    formats.Add(BuildFormat(cf));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Could not read conditional format for cell {Address}", cell.Address);
        }

        var first = formats.FirstOrDefault();
        var merged = cell.MergedRange();
        var covered = merged is not null && !merged.FirstCell().Address.Equals(cell.Address);

        object? nativeValue = cell.DataType switch
        {
            XLDataType.Number   => (object)cell.Value.GetNumber(),
            XLDataType.Text     => cell.Value.GetText(),
            XLDataType.DateTime => cell.Value.GetDateTime(),
            XLDataType.Boolean  => cell.Value.GetBoolean(),
            XLDataType.TimeSpan => cell.Value.GetTimeSpan(),
            _                   => null   // Blank and Error → null
        };

        return new ExcelCellStructure(
            textValue, dvType, dvFormula, first?.Operator,
            dvOperator, dvFormula2, first?.Type, first?.Value, first?.Value2,
            nativeValue,
            formats.Count == 0 ? null : formats,
            covered,
            covered ? 1 : merged?.RowCount() ?? 1,
            dvRelative, dvRelative2,
            overlaps.FirstOrDefault(o => o.Area.Contains(cell.Address.RowNumber, cell.Address.ColumnNumber))?.Ignored,
            covered ? merged!.RangeAddress.ToString() : null);
    }

    private static ExcelConditionalFormat BuildFormat(IXLConditionalFormat cf)
    {
        // The entry itself can be null: minimum and maximum of a colour scale have no value.
        string? Value(int key) => cf.Values.TryGetValue(key, out var value) ? value?.Value : null;

        string? relative = null;
        if (cf.ConditionalFormatType == XLConditionalFormatType.Expression
            || (cf.ConditionalFormatType == XLConditionalFormatType.CellIs
                && cf.Values.Values.All(v => v is null || v.IsFormula)))
        {
            var first = ToRelative(Value(1), cf.Ranges);
            var second = ToRelative(Value(2), cf.Ranges);
            if (first is not null && (second is not null || Value(2) is null))
                relative = first + "\n" + second;
        }

        return new ExcelConditionalFormat(
            cf.ConditionalFormatType.ToString(), cf.Operator.ToString(), Value(1), Value(2))
        {
            RelativeValues = relative,
            Details = DescribeFormat(cf)
        };
    }

    // The condition only; how the format looks (colours) is not part of it.
    private static string? DescribeFormat(IXLConditionalFormat cf)
    {
        // "Percent 33, Percent 67"; Minimum and Maximum have no value.
        string Thresholds() => string.Join(", ", cf.ContentTypes.OrderBy(t => t.Key).Select(t =>
            $"{(cf.IconSetOperators.TryGetValue(t.Key, out var op) && op == XLCFIconSetOperator.GreaterThan ? "> " : "")}{t.Value}" +
            (cf.Values.TryGetValue(t.Key, out var v) && !string.IsNullOrEmpty(v?.Value) ? $" {v.Value}" : "")));

        return cf.ConditionalFormatType switch
        {
            XLConditionalFormatType.ColorScale => $"colour scale ({Thresholds()})",
            XLConditionalFormatType.DataBar    => $"data bar ({Thresholds()})",
            XLConditionalFormatType.IconSet    => $"icon set {cf.IconSetStyle} ({Thresholds()})",
            XLConditionalFormatType.Top10      =>
                $"{(cf.Bottom ? "bottom" : "top")} {(cf.Values.TryGetValue(1, out var n) ? n?.Value : null)}{(cf.Percent ? " percent" : "")}",
            XLConditionalFormatType.TimePeriod => $"date in {cf.TimePeriod}",
            _ => null
        };
    }

    // Excel writes the formula of a rule as it reads in the top left cell of the area the rule applies to.
    private static string? ToRelative(string? formula, IEnumerable<IXLRange> ranges)
    {
        if (string.IsNullOrWhiteSpace(formula)) return null;
        var addresses = ranges.Select(r => r.RangeAddress).ToList();
        try
        {
            return FormulaConverter.ToR1C1(formula.TrimStart('='),
                addresses.Min(a => a.FirstAddress.RowNumber), addresses.Min(a => a.FirstAddress.ColumnNumber));
        }
        catch (Exception)
        {
            return null;    // no formula the parser knows; the rule is then compared as written
        }
    }
}
