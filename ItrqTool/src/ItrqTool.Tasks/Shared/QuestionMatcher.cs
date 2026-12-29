namespace ItrqTool.Tasks.Shared;

/// <summary>What the matching looks at: the text decides, section and number only break near-ties.</summary>
/// <param name="Cells">The other content of the question; it only tells questions with the same text apart.</param>
public sealed record MatchKey(string Text, string Section, string? Number, string Cells = "")
{
    public static MatchKey Of(string text, string section, string? number, IEnumerable<DiffCell> cells)
        => new(text, section, number, string.Join("\n", cells.Select(c =>
            $"{c.Role}\t{c.RowOffset}\t{DiffText.NormalizeLineBreaks(c.Text)}\t{c.Rules.DvDisplay}\t{c.Rules.CfDisplay}")));
}

/// <summary>The counterpart of one current question.</summary>
/// <param name="PreviousIndex">Index of the matched previous question; -1 when it has none.</param>
/// <param name="Similarity">Base text similarity to the matched question, never including a bonus.</param>
/// <param name="SecondBest">The next-best base similarity; null when there is no second candidate.</param>
public readonly record struct QuestionMatch(int PreviousIndex, double Similarity, double? SecondBest);

/// <summary>
/// Pairs the questions of two years one to one (shared by the three question diffs): optimal assignment over
/// text similarity plus a bonus for the same section and the same number. A pair with the same text outweighs
/// any combination of merely similar pairs, so a question that is still there word for word is always
/// recognised as such.
/// </summary>
public static class QuestionMatcher
{
    private const double MatchThreshold = 0.5;
    private const double SectionBonus = 0.10;
    private const double NumberBonus = 0.10;

    /// <returns>One entry per current question, in order.</returns>
    public static IReadOnlyList<QuestionMatch> Match(
        IReadOnlyList<MatchKey> previous, IReadOnlyList<MatchKey> current, CancellationToken ct = default)
    {
        int m = current.Count, n = previous.Count;
        if (m == 0) return [];
        if (n == 0) return Enumerable.Repeat(new QuestionMatch(-1, 0.0, null), m).ToList();

        var previousTexts = previous.Select(q => TextSimilarity.Normalize(q.Text)).ToArray();
        var currentTexts = current.Select(q => TextSimilarity.Normalize(q.Text)).ToArray();

        // A score with bonuses is at most 1.2 and there are at most min(m, n) pairs. So one pair whose text is
        // the same apart from case and spacing outweighs all similar pairs together, and one pair with exactly
        // the same text outweighs all of those together.
        int pairs = Math.Min(m, n);
        double sameNormalizedWeight = 2.0 * (pairs + 1);
        double sameTextWeight = sameNormalizedWeight * (pairs + 2);

        var similarity = new double[m, n];
        var score = new double[m, n];
        var weight = new double[m, n];

        // The rows are independent, and the text similarity is nearly all of a diff's run time.
        Parallel.For(0, m, new ParallelOptions { CancellationToken = ct }, i =>
        {
            for (int j = 0; j < n; j++)
            {
                double s = TextSimilarity.ScoreNormalized(currentTexts[i], previousTexts[j]);
                similarity[i, j] = s;
                score[i, j] = s + Bonus(current[i], previous[j]);
                weight[i, j] = score[i, j]
                    + (DiffText.Same(current[i].Text, previous[j].Text) ? sameTextWeight
                        : currentTexts[i] == previousTexts[j] ? sameNormalizedWeight
                        : 0.0);
            }
        });

        var assignment = HungarianAlgorithm.SolveMaximumAssignment(weight);
        SettleTwins(previous, current, assignment);

        var matches = new List<QuestionMatch>(m);
        for (int i = 0; i < m; i++)
        {
            int j = assignment[i];
            matches.Add(j >= 0 && score[i, j] >= MatchThreshold
                ? new QuestionMatch(j, similarity[i, j], SecondBest(similarity, i, j))
                : new QuestionMatch(-1, 0.0, null));
        }
        return matches;
    }

    // Questions with the same text in the same section ("Please describe the measures") weigh the same above, so
    // who is paired with whom among them is chance. Here number, then equal cells, then order decide.
    private static void SettleTwins(IReadOnlyList<MatchKey> previous, IReadOnlyList<MatchKey> current, int[] assignment)
    {
        static (string, string) Twin(MatchKey q) => (DiffText.NormalizeLineBreaks(q.Text), q.Section);
        var previousTwins = Enumerable.Range(0, previous.Count).ToLookup(j => Twin(previous[j]));
        var takenBy = new Dictionary<int, int>();
        for (int i = 0; i < assignment.Length; i++)
            if (assignment[i] >= 0) takenBy[assignment[i]] = i;

        foreach (var group in Enumerable.Range(0, current.Count).GroupBy(i => Twin(current[i])))
        {
            // Only questions that are paired within the group or not at all.
            var twins = previousTwins[group.Key].ToHashSet();
            var ofCurrent = group.Where(i => assignment[i] < 0 || twins.Contains(assignment[i])).ToList();
            var ofPrevious = twins.Where(j => !takenBy.TryGetValue(j, out int i) || ofCurrent.Contains(i)).Order().ToList();
            if (ofPrevious.Count == 0 || Math.Max(ofCurrent.Count, ofPrevious.Count) < 2) continue;

            // All order terms together are less than one pair of equal cells, and those less than one number.
            int size = Math.Max(ofCurrent.Count, ofPrevious.Count);
            double cellsWeight = size + 1, numberWeight = cellsWeight * (size + 1);
            var weight = new double[ofCurrent.Count, ofPrevious.Count];
            for (int a = 0; a < ofCurrent.Count; a++)
                for (int b = 0; b < ofPrevious.Count; b++)
                {
                    var (now, before) = (current[ofCurrent[a]], previous[ofPrevious[b]]);
                    double distance = (double)(a - b) / size;
                    weight[a, b] = 1 - distance * distance
                        + (now.Cells == before.Cells ? cellsWeight : 0)
                        + (!string.IsNullOrEmpty(now.Number) && now.Number == before.Number ? numberWeight : 0);
                }

            var settled = HungarianAlgorithm.SolveMaximumAssignment(weight);
            for (int a = 0; a < ofCurrent.Count; a++)
                assignment[ofCurrent[a]] = settled[a] >= 0 ? ofPrevious[settled[a]] : -1;
        }
    }

    private static double Bonus(MatchKey a, MatchKey b)
    {
        double bonus = 0.0;
        if (!string.IsNullOrEmpty(a.Section) && string.Equals(a.Section, b.Section, StringComparison.Ordinal))
            bonus += SectionBonus;
        if (!string.IsNullOrEmpty(a.Number) && string.Equals(a.Number, b.Number, StringComparison.Ordinal))
            bonus += NumberBonus;
        return bonus;
    }

    private static double? SecondBest(double[,] similarity, int row, int matchedColumn)
    {
        double? best = null;
        for (int j = 0; j < similarity.GetLength(1); j++)
            if (j != matchedColumn && (best is null || similarity[row, j] > best))
                best = similarity[row, j];
        return best;
    }
}
