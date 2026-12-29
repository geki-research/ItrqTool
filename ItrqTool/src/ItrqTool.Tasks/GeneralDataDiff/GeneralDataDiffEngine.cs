using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.GeneralDataDiff;

public static class GeneralDataDiffEngine
{
    public static DiffResult Diff(
        IReadOnlyList<GeneralDataQuestion> oldQuestions,
        IReadOnlyList<GeneralDataQuestion> newQuestions,
        CancellationToken ct = default)
    {
        static MatchKey Key(GeneralDataQuestion q) => new(q.QuestionText, q.SectionName, q.QuestionNumber);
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
            bool textChanged    = !DiffText.Same(oldQ.QuestionText, newQ.QuestionText);
            bool numberChanged  = !string.Equals(oldQ.QuestionNumber, newQ.QuestionNumber, StringComparison.Ordinal);
            bool sectionChanged = HeaderRenames.IsMove(oldQ.SectionName, newQ.SectionName, renames);
            var answerChanges      = DiffAnswerCells(oldQ.AnswerCells, newQ.AnswerCells);
            var explanationChanges = DiffExplanationCells(oldQ.ExplanationCells, newQ.ExplanationCells);
            var otherChanges       = DiffCells.Compare(oldQ.OtherCells, newQ.OtherCells);

            if (textChanged || numberChanged || sectionChanged
                || answerChanges.Count > 0 || explanationChanges.Count > 0 || otherChanges.Count > 0)
                changed.Add(new ChangedQuestion(
                    oldQ, newQ, match.Similarity, match.SecondBest,
                    textChanged, numberChanged,
                    AnswerCellsChanged: answerChanges.Count > 0,
                    ExplanationCellsChanged: explanationChanges.Count > 0,
                    answerChanges, explanationChanges,
                    sectionChanged, otherChanges));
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
