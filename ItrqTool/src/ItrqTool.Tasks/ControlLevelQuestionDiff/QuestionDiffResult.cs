using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.ControlLevelQuestionDiff;

public sealed record AddedQuestion(AuditQuestion Question);

public sealed record RemovedQuestion(AuditQuestion Question);

public sealed record ChangedQuestion(
    AuditQuestion OldQuestion,
    AuditQuestion NewQuestion,
    double  SimilarityScore,
    double? SecondBestSimilarity,
    bool    TextChanged,
    bool    NumberChanged,
    bool    SectionChanged,    // moved to another section; false when the section was renamed
    bool    ChapterChanged,    // same for the chapter
    IReadOnlyList<DiffCellChange> CellChanges
)
{
    public bool DvChanged => CellChanges.Any(c => c.DvChanged);
    public bool CfChanged => CellChanges.Any(c => c.CfChanged);
}

public sealed record UnchangedQuestion(
    AuditQuestion Question,
    double? SecondBestSimilarity,
    AuditQuestion PreviousQuestion
);

public sealed record DiffResult(
    IReadOnlyList<AddedQuestion>      Added,
    IReadOnlyList<RemovedQuestion>    Removed,
    IReadOnlyList<ChangedQuestion>    Changed,
    IReadOnlyList<UnchangedQuestion>  Unchanged,
    IReadOnlyList<HeaderRename>       RenamedSections,
    IReadOnlyList<HeaderRename>       RenamedChapters
);
