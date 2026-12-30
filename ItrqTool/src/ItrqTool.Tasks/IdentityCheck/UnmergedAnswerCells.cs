using ItrqTool.Domain;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>An answer whose explanations take up several rows; <paramref name="Rows"/> ascending, the first one is its anchor.</summary>
public sealed record MultiRowAnswer(string Id, IReadOnlyList<int> Rows);

/// <summary>
/// Finds answers of this year's template that cover several rows without their input cells being merged over
/// them. Such a cell in the second row can be filled in, but validation and inject read the first row only
/// (user decision 2026-12-30: this is a flaw of the template, to be corrected before the validation).
/// Explanation cells belong to single rows and are not looked at.
/// </summary>
public static class UnmergedAnswerCells
{
    /// <param name="columns">The columns with one cell per answer.</param>
    public static IEnumerable<TaskMessage> Find(
        IExcelStructureReader reader, string path, string sheetName,
        IReadOnlyList<MultiRowAnswer> answers, IReadOnlyList<string> columns)
    {
        if (answers.Count == 0 || columns.Count == 0)
            yield break;

        var cells = reader.ReadCells(path, sheetName,
            answers.SelectMany(a => a.Rows.Skip(1).SelectMany(r => columns.Select(c => $"{c}{r}"))).ToList());

        foreach (var answer in answers)
        {
            var open = columns.Where(c => answer.Rows.Skip(1).Any(r =>
                !(cells.TryGetValue($"{c}{r}", out var cell) && cell.IsCoveredByMerge))).ToList();
            if (open.Count == 0)
                continue;
            yield return new TaskMessage(MessageSeverity.Warning,
                $"{Path.GetFileName(path)}, '{sheetName}': {answer.Id} covers rows {Join(answer.Rows)}, but " +
                (open.Count == 1 ? $"column {open[0]} is" : $"columns {Join(open)} are") +
                $" not merged over them; only row {answer.Rows[0]} is used. Merge the cells.", DateTimeOffset.Now);
        }
    }

    private static string Join<T>(IReadOnlyList<T> items) =>
        items.Count == 1 ? $"{items[0]}" : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";
}
