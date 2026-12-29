using ItrqTool.Domain;

namespace ItrqTool.Tasks.Shared;

/// <summary>
/// The warning about cells with two data-validation rules. It is meant for the user of the app and never goes into the
/// feedback checklist: such rules come from the auditor's template, not from the unit.
/// </summary>
public static class OverlappingRuleMessages
{
    private const int MaxRanges = 20;

    /// <summary>For a task that wrote a copy of <paramref name="templatePath"/>.</summary>
    public static IEnumerable<TaskMessage> OnWrite(string templatePath, IEnumerable<OverlappingRule>? rules)
        => (rules ?? [])
            .GroupBy(r => (r.SheetName, r.Enforced, r.Ignored))
            .Select(g => g.First() with { Range = Limit(g.Select(r => r.Range).Distinct().ToList()) })
            .Select(r => Warning(
            $"{Describe(Path.GetFileName(templatePath), r)} The output keeps only the enforced rule."));

    public static TaskMessage Warning(string text) => new(MessageSeverity.Warning, text, DateTimeOffset.Now);

    /// <param name="workbook">How the user knows the workbook, e.g. its file name.</param>
    public static string Describe(string workbook, OverlappingRule rule)
        => $"{workbook}, '{rule.SheetName}'!{rule.Range}: two data-validation rules. " +
           $"Excel enforces the first: {Format(rule.Enforced)}. It ignores the second: {Format(rule.Ignored)}.";

    /// <summary>One entry per pair of rules, with all its cells. A cell hidden by a merge is left out: no rule matters there.</summary>
    public static IReadOnlyList<OverlappingRule> FromCells(
        string sheetName, IEnumerable<KeyValuePair<string, ExcelCellStructure>> cells)
        => cells
            .Where(c => c.Value is { IgnoredDataValidation: not null, IsCoveredByMerge: false })
            .GroupBy(c => (
                Enforced: new DvRuleSpec(c.Value.DataValidationType!, c.Value.DataValidationOperator,
                    c.Value.DataValidationFormula, c.Value.DataValidationFormula2),
                Ignored: c.Value.IgnoredDataValidation!))
            .Select(g => new OverlappingRule(sheetName, Join(g.Select(c => c.Key)), g.Key.Enforced, g.Key.Ignored))
            .ToList();

    // "H5:H9, L3": cells below each other are joined.
    private static string Join(IEnumerable<string> addresses)
    {
        var parts = new List<string>();
        var cells = addresses.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(a => (Column: a.TrimEnd("0123456789".ToCharArray()).ToUpperInvariant(), Address: a))
            .Select(a => (a.Column, Row: int.Parse(a.Address[a.Column.Length..])));
        foreach (var column in cells.GroupBy(c => c.Column).OrderBy(c => c.Key.Length).ThenBy(c => c.Key, StringComparer.Ordinal))
        {
            var rows = column.Select(c => c.Row).Order().ToList();
            for (var i = 0; i < rows.Count; i++)
            {
                var first = rows[i];
                while (i + 1 < rows.Count && rows[i + 1] == rows[i] + 1) i++;
                parts.Add(rows[i] == first ? $"{column.Key}{first}" : $"{column.Key}{first}:{column.Key}{rows[i]}");
            }
        }
        return Limit(parts);
    }

    private static string Limit(IReadOnlyList<string> ranges)
        => ranges.Count <= MaxRanges ? string.Join(", ", ranges)
            : $"{string.Join(", ", ranges.Take(MaxRanges))} and {ranges.Count - MaxRanges} more";

    private static string Format(DvRuleSpec rule)
        => DvDisplayFormatter.FormatFull(rule.Type, rule.Operator, rule.Formula, rule.Formula2, listItems: null);
}
