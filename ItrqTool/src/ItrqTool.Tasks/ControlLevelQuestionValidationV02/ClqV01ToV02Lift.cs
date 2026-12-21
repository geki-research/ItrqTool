using ItrqTool.Tasks.ControlLevelQuestionValidationV01;

namespace ItrqTool.Tasks.ControlLevelQuestionValidationV02;

// ── ClqV01ToV02Lift — carries a v01 PREVIOUS response into v02 shape ──
//
// CLQ v02 validation against a v01 previous year (ControlLevelQuestionValidation_v02_prev_v01) reads the
// previous response with the v01 config and profile (ProvidedBy M, XrefId N), then lifts it here, because
// alignment and every check are homogeneous in one question type (cf. RlqV01ToV02Lift, GdV01ToV02Lift).
//
// The lift is total and lossless: ClqV02Question carries every ClqV01Question field plus the answer-stability
// fields (K), which v01 does not have and are set to null (the stability checks read the current response
// only). Blank and duplicated XrefIds pass through unchanged, so they are still reported as malformed keys.
public static class ClqV01ToV02Lift
{
    public static IReadOnlyList<ClqV02Question> Lift(IReadOnlyList<ClqV01Question> previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return previous.Select(Lift).ToList();
    }

    public static ClqV02Question Lift(ClqV01Question q)
    {
        ArgumentNullException.ThrowIfNull(q);
        return new ClqV02Question(
            RowNumber:                 q.RowNumber,
            XrefId:                    q.XrefId,
            QuestionNumber:            q.QuestionNumber,
            QuestionText:              q.QuestionText,
            OriginalText:              q.OriginalText,
            ChapterName:               q.ChapterName,
            SectionName:               q.SectionName,
            Guidance:                  q.Guidance,
            PreviousAnswer:            q.PreviousAnswer,
            Answer:                    q.Answer,
            Strengths:                 q.Strengths,
            Weaknesses:                q.Weaknesses,
            ProvidedBy:                q.ProvidedBy,
            AnswerDvType:              q.AnswerDvType,
            AnswerDvFormula:           q.AnswerDvFormula,
            AnswerDvOperator:          q.AnswerDvOperator,
            AnswerDvFormula2:          q.AnswerDvFormula2,
            NumberFormatUnrecognized:  q.NumberFormatUnrecognized,
            AnswerStability:           null,   // column K does not exist in v01
            AnswerStabilityDvType:     null,
            AnswerStabilityDvFormula:  null,
            AnswerStabilityDvOperator: null,
            AnswerStabilityDvFormula2: null);
    }
}
