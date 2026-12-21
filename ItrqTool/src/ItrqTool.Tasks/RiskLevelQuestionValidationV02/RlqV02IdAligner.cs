using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.RiskLevelQuestionValidationV02;

// ── RlqV02IdAligner — alignment for RLQ v02 validation against a v01 previous year ──
//
// XrefIdOnlyAligner for RLQ: within-year as AlignmentEngine, cross-year by XrefId only (PO decision 2026-12-21).
// RiskLevelQuestionValidation_v02 (v02 previous year) keeps the engine's text-and-key matching.
public static class RlqV02IdAligner
{
    public static AlignmentResult<RlqV02Question> Align(
        IReadOnlyList<RlqV02Question> currentResponse,
        IReadOnlyList<RlqV02Question> emptyTemplate,
        IReadOnlyList<RlqV02Question> previousResponse) =>
        XrefIdOnlyAligner.Align(currentResponse, emptyTemplate, previousResponse);
}
