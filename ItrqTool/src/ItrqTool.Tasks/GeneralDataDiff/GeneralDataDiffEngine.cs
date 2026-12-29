using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.GeneralDataDiff;

public static class GeneralDataDiffEngine
{
    public static DiffResult Diff(
        IReadOnlyList<GeneralDataQuestion> oldQuestions,
        IReadOnlyList<GeneralDataQuestion> newQuestions,
        CancellationToken ct = default)
    {
        static MatchKey Key(GeneralDataQuestion q) => MatchKey.Of(
            q.QuestionText, q.SectionName, q.QuestionNumber,
            q.AnswerCells.Select(c => new DiffCell(c.Column, c.RowOffset, c.Column, 0, c.Text, c.Rules))
                .Concat(q.ExplanationCells.Select(c => new DiffCell(DiffCells.Explanation, c.RowOffset, "", 0, c.Text, c.Rules)))
                .Concat(q.OtherCells));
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

        static QuestionCells CellsOf(GeneralDataQuestion q) => new(q.RowNumber, q.OtherCells);
        var cellChangesOfPairs = QuestionCellsComparer.Compare(
            pairs.Select(p => (CellsOf(p.Old), CellsOf(p.New))).ToList(),
            oldQuestions.Select(CellsOf), newQuestions.Select(CellsOf));

        var changed   = new List<ChangedQuestion>();
        var unchanged = new List<UnchangedQuestion>();
        foreach (var ((oldQ, newQ, match), cellChanges) in pairs.Zip(cellChangesOfPairs))
        {
            bool textChanged    = !DiffText.Same(oldQ.QuestionText, newQ.QuestionText);
            bool numberChanged  = !string.Equals(oldQ.QuestionNumber, newQ.QuestionNumber, StringComparison.Ordinal);
            bool sectionChanged = HeaderRenames.IsMove(oldQ.SectionName, newQ.SectionName, renames);
            var answerChanges      = DiffAnswerCells(oldQ.AnswerCells, newQ.AnswerCells);
            var explanationChanges = DiffExplanationCells(oldQ.ExplanationCells, newQ.ExplanationCells);

            if (textChanged || numberChanged || sectionChanged
                || answerChanges.Count > 0 || explanationChanges.Count > 0 || cellChanges.Count > 0)
                changed.Add(new ChangedQuestion(
                    oldQ, newQ, match.Similarity, match.SecondBest,
                    textChanged, numberChanged,
                    AnswerCellsChanged: answerChanges.Count > 0,
                    ExplanationCellsChanged: explanationChanges.Count > 0,
                    answerChanges, explanationChanges,
                    sectionChanged, cellChanges));
            else
                unchanged.Add(new UnchangedQuestion(newQ, match.SecondBest, oldQ));
        }

        var matchedOld = matches.Select(m => m.PreviousIndex).ToHashSet();
        return new DiffResult(
            newQuestions.Where((_, i) => matches[i].PreviousIndex < 0).Select(q => new AddedQuestion(q)).ToList(),
            oldQuestions.Where((_, j) => !matchedOld.Contains(j)).Select(q => new RemovedQuestion(q)).ToList(),
            changed, unchanged, renames);
    }

    // ── Per-cell diff ─────────────────────────────────────────────────────────────

    private static List<AnswerCellChange> DiffAnswerCells(
        IReadOnlyList<GeneralDataAnswerCell> oldCells, IReadOnlyList<GeneralDataAnswerCell> newCells)
    {
        var oldByKey = oldCells.ToDictionary(c => (c.RowOffset, c.Column));
        var newByKey = newCells.ToDictionary(c => (c.RowOffset, c.Column));

        var changes = new List<AnswerCellChange>();
        foreach (var key in oldByKey.Keys.Union(newByKey.Keys)
                     .OrderBy(k => k.RowOffset).ThenBy(k => k.Column, StringComparer.Ordinal))
        {
            var oldCell = oldByKey.GetValueOrDefault(key);
            var newCell = newByKey.GetValueOrDefault(key);
            var change = new AnswerCellChange(
                key.RowOffset, key.Column, oldCell, newCell,
                TextChanged: !DiffText.Same(oldCell?.Text, newCell?.Text),
                DvChanged: CellRules.DvDiffers(oldCell?.Rules, newCell?.Rules),
                CfChanged: CellRules.CfDiffers(oldCell?.Rules, newCell?.Rules));
            if (oldCell is null || newCell is null || change.TextChanged || change.DvChanged || change.CfChanged)
                changes.Add(change);
        }
        return changes;
    }

    private static List<ExplanationCellChange> DiffExplanationCells(
        IReadOnlyList<GeneralDataExplanationCell> oldCells, IReadOnlyList<GeneralDataExplanationCell> newCells)
    {
        var oldByKey = oldCells.ToDictionary(c => c.RowOffset);
        var newByKey = newCells.ToDictionary(c => c.RowOffset);

        var changes = new List<ExplanationCellChange>();
        foreach (var key in oldByKey.Keys.Union(newByKey.Keys).Order())
        {
            var oldCell = oldByKey.GetValueOrDefault(key);
            var newCell = newByKey.GetValueOrDefault(key);
            var change = new ExplanationCellChange(
                key, oldCell, newCell,
                TextChanged: !DiffText.Same(oldCell?.Text, newCell?.Text),
                DvChanged: CellRules.DvDiffers(oldCell?.Rules, newCell?.Rules),
                CfChanged: CellRules.CfDiffers(oldCell?.Rules, newCell?.Rules));
            if (oldCell is null || newCell is null || change.TextChanged || change.DvChanged || change.CfChanged)
                changes.Add(change);
        }
        return changes;
    }
}
