using ItrqTool.Tasks.ControlLevelQuestionValidationV02;

namespace ItrqTool.Tasks.ControlLevelQuestionValidationV01;

// ── ClqV02ToV01Lift — carries a v02 PREVIOUS response into v01 shape ──
//
// CLQ v01 validation against a v02 previous year (ControlLevelQuestionValidation_v01_prev_v02) reads the
// previous response with the v02 config and profile (ProvidedBy N, XrefId O), then lifts it here, because
// alignment and every check are homogeneous in one question type. The counterpart of ClqV01ToV02Lift.
//
// The answer-stability fields (K) are dropped: v01 has no such column and no check compares the previous
// year's rating (as in ControlLevelQuestionValidation_v02). Every other field is copied. Blank and duplicated
// XrefIds pass through unchanged, so they are still reported as malformed keys.
public static class ClqV02ToV01Lift
{
    public static IReadOnlyList<ClqV01Question> Lift(IReadOnlyList<ClqV02Question> previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return previous.Select(Lift).ToList();
    }

    public static ClqV01Question Lift(ClqV02Question q)
    {
        ArgumentNullException.ThrowIfNull(q);
        return new ClqV01Question(
            RowNumber:                q.RowNumber,
            XrefId:                   q.XrefId,
            QuestionNumber:           q.QuestionNumber,
            QuestionText:             q.QuestionText,
            OriginalText:             q.OriginalText,
            ChapterName:              q.ChapterName,
            SectionName:              q.SectionName,
            Guidance:                 q.Guidance,
            PreviousAnswer:           q.PreviousAnswer,
            Answer:                   q.Answer,
            Strengths:                q.Strengths,
            Weaknesses:               q.Weaknesses,
            ProvidedBy:               q.ProvidedBy,
            AnswerDvType:             q.AnswerDvType,
            AnswerDvFormula:          q.AnswerDvFormula,
            AnswerDvOperator:         q.AnswerDvOperator,
            AnswerDvFormula2:         q.AnswerDvFormula2,
            NumberFormatUnrecognized: q.NumberFormatUnrecognized);
    }
}
