namespace ItrqTool.Tasks.Shared;

/// <summary>The compared cells of one question and the sheet row it starts at.</summary>
public sealed record QuestionCells(int Row, IReadOnlyList<DiffCell> Cells);

/// <summary>
/// Compares the cells of all matched questions. A merged cell that spans several questions (one overall rating
/// for a section, say) stands in the row of the first one but belongs to all of them. It is compared once, at
/// the first matched question it spans in both years; otherwise a new first question would make it look
/// removed.
/// </summary>
public static class QuestionCellsComparer
{
    /// <returns>The changes per pair, in order.</returns>
    public static IReadOnlyList<IReadOnlyList<DiffCellChange>> Compare(
        IReadOnlyList<(QuestionCells Old, QuestionCells New)> pairs,
        IEnumerable<QuestionCells> allOld, IEnumerable<QuestionCells> allNew)
    {
        var (old, @new) = (new Year(allOld), new Year(allNew));

        // Two merged cells belong together when they span more common questions than either does with another.
        var common = new Dictionary<(DiffCell Old, DiffCell New), int>();
        foreach (var pair in pairs)
            foreach (var role in Roles(old.Spanning(pair.Old), @new.Spanning(pair.New)))
                if (Find(old.Spanning(pair.Old), role) is { } o && Find(@new.Spanning(pair.New), role) is { } n)
                    common[(o, n)] = common.GetValueOrDefault((o, n)) + 1;
        bool BelongTogether(DiffCell o, DiffCell n)
            => common[(o, n)] == common.Where(c => c.Key.Old == o).Max(c => c.Value)
               || common[(o, n)] == common.Where(c => c.Key.New == n).Max(c => c.Value);

        var compared = new HashSet<DiffCell>();
        var results = new List<IReadOnlyList<DiffCellChange>>(pairs.Count);
        foreach (var pair in pairs)
        {
            var oldCells = old.Own(pair.Old).ToList();
            var newCells = @new.Own(pair.New).ToList();
            var (oldSpanning, newSpanning) = (old.Spanning(pair.Old), @new.Spanning(pair.New));
            foreach (var role in Roles(oldSpanning, newSpanning))
            {
                var (o, n) = (Find(oldSpanning, role), Find(newSpanning, role));
                if (o is not null && n is not null && !BelongTogether(o, n)) continue;

                // One year may have a cell per question where the other has one for all of them.
                bool single = o is null ? Find(oldCells, role) is not null : n is null && Find(newCells, role) is not null;
                bool first = (o is not null && compared.Add(o)) | (n is not null && compared.Add(n));
                if (!first && !single) continue;
                if (o is not null) oldCells.Add(o with { RowOffset = 0 });
                if (n is not null) newCells.Add(n with { RowOffset = 0 });
            }
            results.Add(DiffCells.Compare(oldCells, newCells));
        }
        return results;
    }

    private static IEnumerable<string> Roles(IEnumerable<DiffCell> a, IEnumerable<DiffCell> b)
        => a.Concat(b).Select(c => c.Role).Distinct(StringComparer.OrdinalIgnoreCase);

    private static DiffCell? Find(IEnumerable<DiffCell> cells, string role)
        => cells.FirstOrDefault(c => c.RowOffset == 0 && string.Equals(c.Role, role, StringComparison.OrdinalIgnoreCase));

    private sealed class Year
    {
        private readonly HashSet<DiffCell> _spanning;

        public Year(IEnumerable<QuestionCells> questions)
        {
            var all = questions.ToList();
            _spanning = all.SelectMany(q => q.Cells.Where(c => c.RowOffset == 0))
                .Where(c => c.LastRow > c.Row && all.Any(q => q.Row > c.Row && q.Row <= c.LastRow))
                .ToHashSet();
        }

        /// <summary>The cells only this question has.</summary>
        public IEnumerable<DiffCell> Own(QuestionCells question) => question.Cells.Where(c => !_spanning.Contains(c));

        /// <summary>The merged cells that span this question and others.</summary>
        public IReadOnlyList<DiffCell> Spanning(QuestionCells question)
            => _spanning.Where(c => c.Row <= question.Row && question.Row <= c.LastRow).ToList();
    }
}
