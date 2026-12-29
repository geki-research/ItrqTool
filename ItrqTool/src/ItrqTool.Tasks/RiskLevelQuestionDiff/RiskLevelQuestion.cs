using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.RiskLevelQuestionDiff;

public sealed record RiskLevelQuestion(
    string  SectionName,
    string  QuestionText,
    string  ExplanationPrompt,
    string? QuestionNumber,    // read directly from column B; null only on header/section rows
    int     RowNumber,
    // The answer cell, the rules of the explanation cell and the additional columns that are compared; blank
    // cells without a rule are left out.
    IReadOnlyList<DiffCell> Cells
);
