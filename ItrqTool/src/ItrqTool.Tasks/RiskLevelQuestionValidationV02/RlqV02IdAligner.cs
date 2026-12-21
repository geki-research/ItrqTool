using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.RiskLevelQuestionValidationV02;

// ── RlqV02IdAligner — alignment for RLQ v02 validation against a v01 previous year ──
//
// XrefIdOnlyAligner for RLQ: within-year as AlignmentEngine, cross-year by XrefId only (PO decision 2026-12-21).
// RiskLevelQuestionValidation_v01 and _v02 get the same matching through ValidationPipelineProfile.CrossYearByXrefIdOnly.
public static class RlqV02IdAligner
{
    public static AlignmentResult<RlqV02Question> Align(
        IReadOnlyList<RlqV02Question> currentResponse,
        IReadOnlyList<RlqV02Question> emptyTemplate,
        IReadOnlyList<RlqV02Question> previousResponse) =>
        XrefIdOnlyAligner.Align(currentResponse, emptyTemplate, previousResponse);
}
