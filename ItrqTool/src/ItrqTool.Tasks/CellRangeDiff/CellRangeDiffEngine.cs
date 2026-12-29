using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.CellRangeDiff;

public static class CellRangeDiffEngine
{
    private static readonly ExcelCellStructure Empty = new(null, null, null, null);

    public static CellRangeDiffResult Diff(
        IReadOnlyDictionary<string, ExcelCellStructure> file1,
        IReadOnlyDictionary<string, ExcelCellStructure> file2,
        IReadOnlyList<string> orderedAddresses,
        CompareScope scope,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? lists1 = null,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? lists2 = null)
    {
        var changed = new List<ChangedCell>();
        var unchanged = new List<UnchangedCell>();

        foreach (var address in orderedAddresses)
        {
            var c1 = file1.TryGetValue(address, out var v1) ? v1 : Empty;
            var c2 = file2.TryGetValue(address, out var v2) ? v2 : Empty;

            // Trim before comparing — leading/trailing whitespace is not a meaningful change
            bool textChanged = !string.Equals(
                (c1.TextValue ?? "").Trim(),
                (c2.TextValue ?? "").Trim(),
                StringComparison.Ordinal);

            bool dvChanged = false;
            bool cfChanged = false;

            if (scope == CompareScope.ValueAndDvCf)
            {
                var rules1 = CellRules.Of(c1, lists1);
                var rules2 = CellRules.Of(c2, lists2);
                dvChanged = CellRules.DvDiffers(rules1, rules2);
                cfChanged = CellRules.CfDiffers(rules1, rules2);
            }

            if (textChanged || dvChanged || cfChanged)
                changed.Add(new ChangedCell(address, c1, c2, textChanged, dvChanged, cfChanged));
            else
                unchanged.Add(new UnchangedCell(address, c1));
        }

        return new CellRangeDiffResult(changed, unchanged);
    }
}
