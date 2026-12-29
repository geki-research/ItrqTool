using ClosedXML.Excel;
using ItrqTool.Domain;

namespace ItrqTool.Infrastructure.Excel;

public sealed class ClosedXmlTemplateWriter : IExcelTemplateWriter
{
    public IReadOnlyList<OverlappingRule> Populate(
        string templatePath,
        string sheetName,
        IReadOnlyList<CellWriteEntry> cells,
        string outputPath)
        => Write(templatePath, [new SheetWriteBatch(sheetName, cells)], outputPath, nameof(sheetName));

    public IReadOnlyList<OverlappingRule> PopulateSheets(
        string templatePath,
        IReadOnlyList<SheetWriteBatch> sheets,
        string outputPath)
        => Write(templatePath, sheets, outputPath, nameof(sheets));

    public IReadOnlyList<OverlappingRule> ApplyValidationRules(
        string templatePath,
        IReadOnlyList<SheetRuleBatch> sheets,
        string outputPath)
    {
        using var workbook = RobustWorkbookLoader.Open(templatePath);
        var resolved = ResolveSheets(workbook, sheets, b => b.SheetName, templatePath, nameof(sheets));

        foreach (var (worksheet, batch) in resolved)
        {
            foreach (var entry in batch.Rules)
            {
                var range = worksheet.Range(entry.Range);
                // Clearing first makes a set a true replace: only this range leaves the old rule.
                range.Clear(XLClearOptions.DataValidation);
                if (entry.Rule is not null)
                    Configure(range.CreateDataValidation(), entry.Rule);
            }
        }

        var overlapping = OverlappingRules.Resolve(workbook);
        workbook.SaveAs(outputPath);
        return overlapping;
    }

    // Constraint only, with Excel's defaults for everything else (agreed scope): ignore blank, in-cell
    // dropdown, Stop alert, no input or error message.
    private static void Configure(IXLDataValidation dv, DvRuleSpec rule)
    {
        if (!Enum.TryParse<XLAllowedValues>(rule.Type, ignoreCase: false, out var allowed)
            || allowed == XLAllowedValues.AnyValue)
            throw new ArgumentException($"Unsupported data-validation type '{rule.Type}'.", nameof(rule));

        dv.AllowedValues = allowed;
        if (rule.Operator is not null)
        {
            if (!Enum.TryParse<XLOperator>(rule.Operator, ignoreCase: false, out var op))
                throw new ArgumentException($"Unsupported data-validation operator '{rule.Operator}'.", nameof(rule));
            dv.Operator = op;
        }
        dv.Value = rule.Formula ?? "";
        dv.MaxValue = rule.Formula2 ?? "";
        dv.IgnoreBlanks = true;
        dv.InCellDropdown = true;
        dv.ShowErrorMessage = true;
        dv.ErrorStyle = XLErrorStyle.Stop;
        dv.ShowInputMessage = false;
    }

    // Resolves every sheet before writing anything, so a missing sheet never leaves a partial output file.
    private static IReadOnlyList<OverlappingRule> Write(
        string templatePath,
        IReadOnlyList<SheetWriteBatch> sheets,
        string outputPath,
        string paramName)
    {
        using var workbook = RobustWorkbookLoader.Open(templatePath);
        var resolved = ResolveSheets(workbook, sheets, b => b.SheetName, templatePath, paramName);

        foreach (var (worksheet, batch) in resolved)
        {
            foreach (var entry in batch.Cells)
            {
                var col  = entry.Column.ToUpperInvariant();
                var cell = worksheet.Cell($"{col}{entry.Row}");
                ExcelStyleHelper.WriteWithStylePreservation(worksheet, cell, col, entry.TypedValue ?? entry.Value);
            }
        }

        var overlapping = OverlappingRules.Resolve(workbook);
        workbook.SaveAs(outputPath);
        return overlapping;
    }

    private static List<(IXLWorksheet Worksheet, TBatch Batch)> ResolveSheets<TBatch>(
        XLWorkbook workbook, IReadOnlyList<TBatch> sheets, Func<TBatch, string> sheetName,
        string templatePath, string paramName)
    {
        var resolved = new List<(IXLWorksheet Worksheet, TBatch Batch)>(sheets.Count);
        var missing = new List<string>();
        foreach (var batch in sheets)
        {
            if (workbook.TryGetWorksheet(sheetName(batch), out var worksheet))
                resolved.Add((worksheet, batch));
            else
                missing.Add(sheetName(batch));
        }

        if (missing.Count == 1)
            throw new ArgumentException(
                $"Worksheet '{missing[0]}' was not found in template '{templatePath}'.",
                paramName);
        if (missing.Count > 1)
            throw new ArgumentException(
                $"Worksheets {string.Join(", ", missing.Select(n => $"'{n}'"))} were not found in template '{templatePath}'.",
                paramName);

        return resolved;
    }
}
