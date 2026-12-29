namespace ItrqTool.Tasks.Shared;

/// <summary>What the matching looks at: the text decides, section and number only break near-ties.</summary>
public sealed record MatchKey(string Text, string Section, string? Number);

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
