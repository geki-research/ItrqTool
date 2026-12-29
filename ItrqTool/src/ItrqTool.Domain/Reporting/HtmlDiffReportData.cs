namespace ItrqTool.Domain.Reporting;

public record HtmlDiffReportData(
    string Title,
    string PreviousWorkbookPath,
    string CurrentWorkbookPath,
    DateTimeOffset GeneratedAt,
    IReadOnlyList<HtmlDiffQuestion>           Added,
    IReadOnlyList<HtmlDiffQuestion>           Removed,
    IReadOnlyList<HtmlDiffChangedQuestion>    Changed,
    IReadOnlyList<HtmlDiffUnchangedQuestion>  Unchanged,
    IReadOnlyList<HtmlDiffRename>? Renames = null,
    IReadOnlyList<string>?         Notices = null   // what the comparison does not cover
);

public record HtmlDiffQuestion(
    string? QuestionNumber,
    string  Chapter,
    string  Section,
    int     RowNumber,          // row in the sheet the question came from
    string  QuestionText,
    IReadOnlyList<HtmlDiffCell> Cells,
    string? Explanation = null  // requested explanation (RLQ)
);

public record HtmlDiffChangedQuestion(
    string  Chapter,
    string  Section,
    int     PreviousRowNumber,
    int     CurrentRowNumber,
    string? PreviousNumber,
    string? CurrentNumber,
    string  OldText,
    string  NewText,
    double  SimilarityScore,
    double? SecondBestSimilarity,
    bool    TextChanged,
    bool    NumberChanged,
    IReadOnlyList<HtmlDiffCellChange> CellChanges,
    string? OldExplanation     = null,
    string? NewExplanation     = null,
    bool    ExplanationChanged = false,
    string? CurrentChapter     = null,   // null: same name as in the previous year
    string? CurrentSection     = null,
    bool    ChapterChanged     = false,  // moved; stays false when the chapter or section was only renamed
    bool    SectionChanged     = false
);

public record HtmlDiffUnchangedQuestion(
    string  Chapter,
    string  Section,
    int     PreviousRowNumber,
    int     CurrentRowNumber,
    string? QuestionNumber,
    string  QuestionText,
    IReadOnlyList<HtmlDiffCell> Cells,
    double  SimilarityScore,    // always 1.0
    double? SecondBestSimilarity,
    string? PreviousChapter = null,      // null: same name in both years
    string? PreviousSection = null,
    IReadOnlyList<HtmlDiffCell>? PreviousCells = null   // the same cells at their previous addresses
);

