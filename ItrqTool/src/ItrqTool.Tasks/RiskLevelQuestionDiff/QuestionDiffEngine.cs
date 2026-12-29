using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.RiskLevelQuestionDiff;

public static class QuestionDiffEngine
{
    public static DiffResult Diff(
        IReadOnlyList<RiskLevelQuestion> oldQuestions,
        IReadOnlyList<RiskLevelQuestion> newQuestions,
        CancellationToken ct = default)
    {
        static MatchKey Key(RiskLevelQuestion q) => new(q.QuestionText, q.SectionName, q.QuestionNumber);
        var matches = QuestionMatcher.Match(
            oldQuestions.Select(Key).ToList(), newQuestions.Select(Key).ToList(), ct);

        var pairs = matches
            .Select((match, i) => (match, New: newQuestions[i]))
            .Where(p => p.match.PreviousIndex >= 0)
            .Select(p => (Old: oldQuestions[p.match.PreviousIndex], p.New, p.match))
            .ToList();
        var renames = HeaderRenames.Find(
            pairs.Select(p => (p.Old.SectionName, p.New.SectionName)).ToList(),
            oldQuestions.Select(q => q.SectionName), newQuestions.Select(q => q.SectionName));

        var changed   = new List<ChangedQuestion>();
        var unchanged = new List<UnchangedQuestion>();
        foreach (var (oldQ, newQ, match) in pairs)
        {
            bool textChanged        = !DiffText.Same(oldQ.QuestionText, newQ.QuestionText);
            bool explanationChanged = !DiffText.Same(oldQ.ExplanationPrompt, newQ.ExplanationPrompt);
            bool numberChanged      = !string.Equals(oldQ.QuestionNumber, newQ.QuestionNumber, StringComparison.Ordinal);
            bool sectionChanged     = HeaderRenames.IsMove(oldQ.SectionName, newQ.SectionName, renames);
            var cellChanges         = DiffCells.Compare(oldQ.Cells, newQ.Cells);

            if (textChanged || explanationChanged || numberChanged || sectionChanged || cellChanges.Count > 0)
                changed.Add(new ChangedQuestion(oldQ, newQ, match.Similarity, match.SecondBest,
                    textChanged, explanationChanged, numberChanged, sectionChanged, cellChanges));
            else
                unchanged.Add(new UnchangedQuestion(newQ, match.SecondBest, oldQ));
        }

        var matchedOld = matches.Select(m => m.PreviousIndex).ToHashSet();
        return new DiffResult(
            newQuestions.Where((_, i) => matches[i].PreviousIndex < 0).Select(q => new AddedQuestion(q)).ToList(),
            oldQuestions.Where((_, j) => !matchedOld.Contains(j)).Select(q => new RemovedQuestion(q)).ToList(),
            changed, unchanged, renames);
    }
}
