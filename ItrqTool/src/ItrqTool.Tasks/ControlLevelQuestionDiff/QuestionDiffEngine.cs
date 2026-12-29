using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.ControlLevelQuestionDiff;

public static class QuestionDiffEngine
{
    public static DiffResult Diff(
        IReadOnlyList<AuditQuestion> oldQuestions,
        IReadOnlyList<AuditQuestion> newQuestions,
        CancellationToken ct = default)
    {
        static MatchKey Key(AuditQuestion q) => MatchKey.Of(
            q.QuestionText, q.SectionName, q.QuestionNumber, q.Cells);
        var matches = QuestionMatcher.Match(
            oldQuestions.Select(Key).ToList(), newQuestions.Select(Key).ToList(), ct);

        var pairs = matches
            .Select((match, i) => (match, New: newQuestions[i]))
            .Where(p => p.match.PreviousIndex >= 0)
            .Select(p => (Old: oldQuestions[p.match.PreviousIndex], p.New, p.match))
            .ToList();
        var renamedSections = HeaderRenames.Find(
            pairs.Select(p => (p.Old.SectionName, p.New.SectionName)).ToList(),
            oldQuestions.Select(q => q.SectionName), newQuestions.Select(q => q.SectionName));
        var renamedChapters = HeaderRenames.Find(
            pairs.Select(p => (p.Old.ChapterName, p.New.ChapterName)).ToList(),
            oldQuestions.Select(q => q.ChapterName), newQuestions.Select(q => q.ChapterName));

        static QuestionCells CellsOf(AuditQuestion q) => new(q.RowNumber, q.Cells);
        var cellChangesOfPairs = QuestionCellsComparer.Compare(
            pairs.Select(p => (CellsOf(p.Old), CellsOf(p.New))).ToList(),
            oldQuestions.Select(CellsOf), newQuestions.Select(CellsOf));

        var changed   = new List<ChangedQuestion>();
        var unchanged = new List<UnchangedQuestion>();
        foreach (var ((oldQ, newQ, match), cellChanges) in pairs.Zip(cellChangesOfPairs))
        {
            bool textChanged    = !DiffText.Same(oldQ.TextAroundNumber, newQ.TextAroundNumber);
            bool numberChanged  = !string.Equals(oldQ.QuestionNumber, newQ.QuestionNumber, StringComparison.Ordinal);
            bool sectionChanged = HeaderRenames.IsMove(oldQ.SectionName, newQ.SectionName, renamedSections);
            bool chapterChanged = HeaderRenames.IsMove(oldQ.ChapterName, newQ.ChapterName, renamedChapters);

            if (textChanged || numberChanged || sectionChanged || chapterChanged || cellChanges.Count > 0)
                changed.Add(new ChangedQuestion(oldQ, newQ, match.Similarity, match.SecondBest,
                    textChanged, numberChanged, sectionChanged, chapterChanged, cellChanges));
            else
                unchanged.Add(new UnchangedQuestion(newQ, match.SecondBest, oldQ));
        }

        var matchedOld = matches.Select(m => m.PreviousIndex).ToHashSet();
        return new DiffResult(
            newQuestions.Where((_, i) => matches[i].PreviousIndex < 0).Select(q => new AddedQuestion(q)).ToList(),
            oldQuestions.Where((_, j) => !matchedOld.Contains(j)).Select(q => new RemovedQuestion(q)).ToList(),
            changed, unchanged, renamedSections, renamedChapters);
    }
}
