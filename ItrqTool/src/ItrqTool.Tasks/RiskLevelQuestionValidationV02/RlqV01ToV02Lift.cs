using ItrqTool.Tasks.RiskLevelQuestionValidationV01;

namespace ItrqTool.Tasks.RiskLevelQuestionValidationV02;

// ── RlqV01ToV02Lift — carries a v01 PREVIOUS response into v02 shape ──
//
// RLQ v02 validation against a v01 previous year (RiskLevelQuestionValidation_v02_prev_v01) reads the
// previous response with the v01 parser, DV roles and config (ProvidedBy O, XrefId Q), then lifts it here,
// because alignment and every check are homogeneous in one question type (cf. GdV01ToV02Lift).
//
// The lift is total and lossless: RlqV02Question carries every RlqV01Question field plus HowExplanation (M),
// which v01 does not have and is set to null. Blank and duplicated XrefIds pass through unchanged, so the
// identity gate still sees them. The native H value and the DV fields are copied, so the deviation check sees
// the previous side exactly as the v01 validator would.
public static class RlqV01ToV02Lift
{
    public static IReadOnlyList<RlqV02Question> Lift(IReadOnlyList<RlqV01Question> previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return previous.Select(Lift).ToList();
    }

    public static RlqV02Question Lift(RlqV01Question q)
    {
        ArgumentNullException.ThrowIfNull(q);
        return new RlqV02Question(
            RowNumber:                  q.RowNumber,
            XrefId:                     q.XrefId,
            OriginalText:               q.OriginalText,
            QuestionText:               q.QuestionText,
            SectionName:                q.SectionName,
            QuestionNumber:             q.QuestionNumber,
            Guidance:                   q.Guidance,
            RequestedType:              q.RequestedType,
            PreviousAnswer:             q.PreviousAnswer,
            Answer:                     q.Answer,
            AnswerDvType:               q.AnswerDvType,
            AnswerDvFormula:            q.AnswerDvFormula,
            AnswerDvOperator:           q.AnswerDvOperator,
            AnswerDvFormula2:           q.AnswerDvFormula2,
            MaterialChange:             q.MaterialChange,
            MaterialChangeDvType:       q.MaterialChangeDvType,
            MaterialChangeDvFormula:    q.MaterialChangeDvFormula,
            MaterialChangeDvOperator:   q.MaterialChangeDvOperator,
            MaterialChangeDvFormula2:   q.MaterialChangeDvFormula2,
            ProvidedBy:                 q.ProvidedBy,
            ExplanationRows:            q.ExplanationRows,
            HowExplanation:             null,   // column M does not exist in v01
            AnswerDvListValues:         q.AnswerDvListValues,
            MaterialChangeDvListValues: q.MaterialChangeDvListValues,
            AnswerNativeValue:          q.AnswerNativeValue);
    }
}
