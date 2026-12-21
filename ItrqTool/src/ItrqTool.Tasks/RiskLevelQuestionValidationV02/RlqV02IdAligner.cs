using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.RiskLevelQuestionValidationV02;

// ── RlqV02IdAligner — alignment for RLQ v02 validation against a v01 previous year ──
//
// Within-year (current vs template), removed questions and malformed keys: AlignmentEngine's, unchanged.
//
// Cross-year (current vs previous): the XrefId ONLY (PO decision 2026-12-21, as GD v02 with a v01 previous
// year). A question whose XrefId exists in the previous year is the same question whatever its wording, so
// the outcome is Agree (PreviousMatch = that question) or Neither. The engine's textual matcher, which would
// turn a reworded question resembling another one into XrefIdConflict and so skip its deviation check, has no
// say here. Whether an id still means the same question is the identity check task's concern.
//
// RiskLevelQuestionValidation_v02 (v02 previous year) keeps the engine's text-and-key matching.
public static class RlqV02IdAligner
{
    public static AlignmentResult<RlqV02Question> Align(
        IReadOnlyList<RlqV02Question> currentResponse,
        IReadOnlyList<RlqV02Question> emptyTemplate,
        IReadOnlyList<RlqV02Question> previousResponse)
    {
        ArgumentNullException.ThrowIfNull(currentResponse);
        ArgumentNullException.ThrowIfNull(emptyTemplate);
        ArgumentNullException.ThrowIfNull(previousResponse);

        var alignment = AlignmentEngine.Align(currentResponse, emptyTemplate, previousResponse);
        return alignment with { Aligned = alignment.Aligned.Select(MatchByXrefIdOnly).ToList() };
    }

    private static AlignedQuestion<RlqV02Question> MatchByXrefIdOnly(AlignedQuestion<RlqV02Question> q) =>
        q.CrossYear == CrossYearOutcome.NotEvaluatedMalformedKey
            ? q
            : q with
            {
                // The engine sets XrefIdCounterpart for every valid key the previous year also has.
                CrossYear        = q.XrefIdCounterpart is null ? CrossYearOutcome.Neither : CrossYearOutcome.Agree,
                PreviousMatch    = q.XrefIdCounterpart,
                MatcherCandidate = null,
                MatcherBaseScore = null,
            };
}
