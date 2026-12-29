using ClosedXML.Excel;
using ClosedXML.Parser;
using ItrqTool.Domain;

namespace ItrqTool.Infrastructure.Excel;

/// <summary>
/// Cells with two data-validation rules. ClosedXML loads both, in file order, but when it saves it lets the last one win,
/// while Excel enforces the first, and it leaves the other one behind without a range (<c>sqref=""</c>, invalid).
/// </summary>
internal static class OverlappingRules
{
    internal readonly record struct Area(int Row1, int Col1, int Row2, int Col2)
    {
        public bool Contains(int row, int col) => row >= Row1 && row <= Row2 && col >= Col1 && col <= Col2;

        public Area? Intersect(Area o)
        {
            var a = new Area(Math.Max(Row1, o.Row1), Math.Max(Col1, o.Col1), Math.Min(Row2, o.Row2), Math.Min(Col2, o.Col2));
            return a.Row1 <= a.Row2 && a.Col1 <= a.Col2 ? a : null;
        }

        public IEnumerable<Area> Without(Area o)
        {
            if (Intersect(o) is not { } x) { yield return this; yield break; }
            if (Row1 < x.Row1) yield return this with { Row2 = x.Row1 - 1 };
            if (x.Row2 < Row2) yield return this with { Row1 = x.Row2 + 1 };
            if (Col1 < x.Col1) yield return new Area(x.Row1, Col1, x.Row2, x.Col1 - 1);
            if (x.Col2 < Col2) yield return new Area(x.Row1, x.Col2 + 1, x.Row2, Col2);
        }

        public override string ToString()
        {
            var first = $"{XLHelper.GetColumnLetterFromNumber(Col1)}{Row1}";
            return Row1 == Row2 && Col1 == Col2 ? first : $"{first}:{XLHelper.GetColumnLetterFromNumber(Col2)}{Row2}";
        }
    }

    internal sealed record Overlap(Area Area, DvRuleSpec Enforced, DvRuleSpec Ignored);

    /// <summary>The cells of the sheet with two rules that differ. Two rules that say the same are no problem.</summary>
    internal static IReadOnlyList<Overlap> Find(IXLWorksheet worksheet) => Analyse(worksheet).Overlaps;

    /// <summary>
    /// To be called before every save: each cell keeps the rule Excel enforces, and no rule without a range is left.
    /// Returns the cells that had two different rules.
    /// </summary>
    internal static IReadOnlyList<OverlappingRule> Resolve(IXLWorkbook workbook)
    {
        var found = new List<OverlappingRule>();
        foreach (var worksheet in workbook.Worksheets)
        {
            var (overlaps, cuts) = Analyse(worksheet);
            found.AddRange(overlaps.Select(o => new OverlappingRule(worksheet.Name, o.Area.ToString(), o.Enforced, o.Ignored)));

            // All ranges go first: adding a range takes its cells away from every other rule.
            foreach (var (rule, _) in cuts.SelectMany(c => c.Remaining)) rule.ClearRanges();
            foreach (var cut in cuts) Place(worksheet, cut);

            worksheet.DataValidations.Delete(rule => !rule.Ranges.Any());
        }
        return found;
    }

    internal static DvRuleSpec Describe(IXLDataValidation rule) => new(
        rule.AllowedValues.ToString(),
        rule.AllowedValues is XLAllowedValues.List or XLAllowedValues.Custom or XLAllowedValues.AnyValue
            ? null : rule.Operator.ToString(),
        rule.Value,
        string.IsNullOrEmpty(rule.MaxValue) ? null : rule.MaxValue);

    // A rule that loses cells to an earlier one; Remaining is what it keeps (possibly nothing).
    private sealed record Cut(Area Before, List<(IXLDataValidation Rule, List<Area> Areas)> Remaining);

    private static (List<Overlap> Overlaps, List<Cut> Cuts) Analyse(IXLWorksheet worksheet)
    {
        var overlaps = new List<Overlap>();
        var cuts = new List<Cut>();
        var taken = new List<(Area Area, DvRuleSpec Rule)>();   // no two of these areas overlap

        foreach (var group in GroupByOriginalRule(worksheet.DataValidations))
        {
            var spec = Describe(group[0].Rule);
            var remaining = new List<(IXLDataValidation Rule, List<Area> Areas)>();
            var changed = false;
            foreach (var (rule, areas) in group)
            {
                var left = areas;
                foreach (var (area, enforced) in taken)
                    foreach (var both in left.Select(a => a.Intersect(area)).OfType<Area>().ToList())
                    {
                        changed = true;
                        if (enforced != spec) overlaps.Add(new Overlap(both, enforced, spec));
                        left = left.SelectMany(a => a.Without(both)).ToList();
                    }
                remaining.Add((rule, left));
            }

            taken.AddRange(remaining.SelectMany(r => r.Areas).Select(a => (a, spec)));
            if (changed) cuts.Add(new Cut(Bounds(group.SelectMany(r => r.Areas)), remaining));
        }
        return (overlaps, cuts);
    }

    private const int MaxFormulaLength = 255;   // Excel's limit

    private static Area Bounds(IEnumerable<Area> areas) => areas.Aggregate((a, b) => new Area(
        Math.Min(a.Row1, b.Row1), Math.Min(a.Col1, b.Col1), Math.Max(a.Row2, b.Row2), Math.Max(a.Col2, b.Col2)));

    // The formula of a rule reads as in the top left cell of its area. With relative references, each remaining piece
    // gets a rule of its own, with the formula rewritten for its top left cell.
    private static void Place(IXLWorksheet worksheet, Cut cut)
    {
        foreach (var (rule, areas) in cut.Remaining)
        {
            var (value, max) = (rule.Value, rule.MaxValue);
            for (var i = 0; i < areas.Count; i++)
            {
                var range = worksheet.Range(areas[i].Row1, areas[i].Col1, areas[i].Row2, areas[i].Col2);
                var movedValue = Move(value, cut.Before, areas[i]);
                var movedMax = Move(max, cut.Before, areas[i]);
                if (Math.Max(movedValue?.Length ?? 0, movedMax?.Length ?? 0) > MaxFormulaLength)
                    throw new InvalidOperationException(
                        $"'{worksheet.Name}'!{cut.Before}: this data-validation rule and an earlier one share cells, and the workbook " +
                        $"can't be saved correctly, because the formula would become longer than {MaxFormulaLength} characters. " +
                        "Remove one of the two rules in Excel.");
                var target = rule;
                if (i == 0 || (movedValue == value && movedMax == max && rule.Value == value && rule.MaxValue == max))
                    rule.AddRange(range);
                else
                {
                    target = range.CreateDataValidation();
                    Copy(rule, target);
                }
                if (target.Value != movedValue) target.Value = movedValue;
                if (target.MaxValue != movedMax) target.MaxValue = movedMax;
            }
        }
    }

    private static void Copy(IXLDataValidation from, IXLDataValidation to)
    {
        to.AllowedValues    = from.AllowedValues;
        to.Operator         = from.Operator;
        to.Value            = from.Value;
        to.MaxValue         = from.MaxValue;
        to.IgnoreBlanks     = from.IgnoreBlanks;
        to.InCellDropdown   = from.InCellDropdown;
        to.ShowErrorMessage = from.ShowErrorMessage;
        to.ErrorStyle       = from.ErrorStyle;
        to.ErrorTitle       = from.ErrorTitle;
        to.ErrorMessage     = from.ErrorMessage;
        to.ShowInputMessage = from.ShowInputMessage;
        to.InputTitle       = from.InputTitle;
        to.InputMessage     = from.InputMessage;
    }

    private static string Move(string formula, Area from, Area to)
    {
        if (string.IsNullOrWhiteSpace(formula)) return formula;
        try
        {
            var text = formula.TrimStart('=');
            var distances = FormulaConverter.ToR1C1(text, from.Row1, from.Col1);
            return distances == FormulaConverter.ToR1C1(text, to.Row1, to.Col1)
                ? formula : FormulaConverter.ToA1(distances, to.Row1, to.Col1);
        }
        catch (Exception)
        {
            return formula;    // no formula the parser knows, e.g. a list of fixed values without quotes
        }
    }

    // Also the messages and the alert: they are part of the rule Excel enforces.
    private static bool Same(IXLDataValidation a, IXLDataValidation b)
        => Describe(a) == Describe(b)
           && (a.IgnoreBlanks, a.InCellDropdown, a.ShowErrorMessage, a.ErrorStyle, a.ErrorTitle, a.ErrorMessage)
           == (b.IgnoreBlanks, b.InCellDropdown, b.ShowErrorMessage, b.ErrorStyle, b.ErrorTitle, b.ErrorMessage)
           && (a.ShowInputMessage, a.InputTitle, a.InputMessage) == (b.ShowInputMessage, b.InputTitle, b.InputMessage);

    // ClosedXML makes one rule per range out of a rule with several ranges; those follow each other and are equal.
    // Two separate rules that look the same can't be told apart from that; ClosedXML itself merges them when it saves.
    private static IEnumerable<List<(IXLDataValidation Rule, List<Area> Areas)>> GroupByOriginalRule(
        IEnumerable<IXLDataValidation> rules)
    {
        List<(IXLDataValidation Rule, List<Area> Areas)>? group = null;
        foreach (var rule in rules)
        {
            var areas = rule.Ranges.Select(r => r.RangeAddress).Where(a => a.IsValid)
                .Select(a => new Area(a.FirstAddress.RowNumber, a.FirstAddress.ColumnNumber,
                    a.LastAddress.RowNumber, a.LastAddress.ColumnNumber)).ToList();
            if (areas.Count == 0) continue;
            if (group is not null && Same(group[0].Rule, rule)) group.Add((rule, areas));
            else
            {
                if (group is not null) yield return group;
                group = [(rule, areas)];
            }
        }
        if (group is not null) yield return group;
    }
}
