using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.RiskLevelQuestionDiff;

public sealed record AddedQuestion(RiskLevelQuestion Question);

public sealed record RemovedQuestion(RiskLevelQuestion Question);

public sealed record ChangedQuestion(
    RiskLevelQuestion OldQuestion,
    RiskLevelQuestion NewQuestion,
    double  SimilarityScore,
    double? SecondBestSimilarity,
    bool    TextChanged,
    bool    ExplanationChanged,
    bool    NumberChanged,
    bool    SectionChanged,    // moved to another section; false when the section was renamed
    IReadOnlyList<DiffCellChange> CellChanges
)
{
    public bool DvChanged => CellChanges.Any(c => c.DvChanged);
    public bool CfChanged => CellChanges.Any(c => c.CfChanged);
}

public sealed record UnchangedQuestion(
    RiskLevelQuestion Question,
    double? SecondBestSimilarity,
    RiskLevelQuestion PreviousQuestion
);

public sealed record DiffResult(
    IReadOnlyList<AddedQuestion>      Added,
    IReadOnlyList<RemovedQuestion>    Removed,
    IReadOnlyList<ChangedQuestion>    Changed,
    IReadOnlyList<UnchangedQuestion>  Unchanged,
    IReadOnlyList<HeaderRename>       RenamedSections
);
