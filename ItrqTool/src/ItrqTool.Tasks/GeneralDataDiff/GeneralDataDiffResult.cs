using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.GeneralDataDiff;

public sealed record AddedQuestion(GeneralDataQuestion Question);

public sealed record RemovedQuestion(GeneralDataQuestion Question);

/// <summary>
/// One per-cell diff entry for answer cells (D/E/F). OldCell is null when the cell was added on the new side;
/// NewCell is null when it was removed. The mapping layer formats the rules to display strings.
/// </summary>
public sealed record AnswerCellChange(
    int     RowOffset,
    string  Column,
    GeneralDataAnswerCell? OldCell,
    GeneralDataAnswerCell? NewCell,
    bool    TextChanged,
    bool    DvChanged,
    bool    CfChanged
)
{
    public string? OldText => OldCell?.Text;
    public string? NewText => NewCell?.Text;
}

/// <summary>
/// Per-cell diff entry for explanation cells (column G). Same semantics as
/// AnswerCellChange minus the Column field (always the explanation column).
/// </summary>
public sealed record ExplanationCellChange(
    int     RowOffset,
    GeneralDataExplanationCell? OldCell,
    GeneralDataExplanationCell? NewCell,
    bool    TextChanged,
    bool    DvChanged,
    bool    CfChanged
)
{
    public string? OldText => OldCell?.Text;
    public string? NewText => NewCell?.Text;
}

public sealed record ChangedQuestion(
    GeneralDataQuestion OldQuestion,
    GeneralDataQuestion NewQuestion,
    double  SimilarityScore,
    double? SecondBestSimilarity,
    bool    TextChanged,                  // the text differs in more than its line-break style
    bool    NumberChanged,
    bool    AnswerCellsChanged,           // AnswerCellChanges non-empty
    bool    ExplanationCellsChanged,      // ExplanationCellChanges non-empty
    IReadOnlyList<AnswerCellChange>      AnswerCellChanges,
    IReadOnlyList<ExplanationCellChange> ExplanationCellChanges,
    bool    SectionChanged,               // moved to another section; false when the section was renamed
    IReadOnlyList<DiffCellChange>        OtherCellChanges
);

public sealed record UnchangedQuestion(
    GeneralDataQuestion Question,         // the new-year question (current side)
    double? SecondBestSimilarity,
    GeneralDataQuestion PreviousQuestion  // the matched previous-year question
)
{
    public int PreviousRowNumber => PreviousQuestion.RowNumber;
}

public sealed record DiffResult(
    IReadOnlyList<AddedQuestion>     Added,
    IReadOnlyList<RemovedQuestion>   Removed,
    IReadOnlyList<ChangedQuestion>   Changed,
    IReadOnlyList<UnchangedQuestion> Unchanged,
    IReadOnlyList<HeaderRename>      RenamedSections
);
