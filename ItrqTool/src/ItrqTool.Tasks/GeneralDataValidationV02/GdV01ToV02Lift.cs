using ItrqTool.Tasks.GeneralDataValidationV01;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV01ToV02Lift — carries a v01 PREVIOUS response into v02 shape ──
//
// GD v02 validation (GeneralDataValidation_v02_prev_v01) reads a v01 previous-year response with the
// v01 parser and DV patcher (v01 config: ProvidedBy O, XrefId Q), then lifts it here so alignment and
// every check stay single-type over GdV02Question. The ValidationPipeline, AlignmentResult<T> and
// IExtensionCheck<T> are homogeneous in T, so a v01 previous cannot be aligned against v02 records
// directly.
//
// The lift is total and lossless: GdV02Answer carries every GdAnswer field plus HowExplanation (M),
// which v01 does not have and is set to null. The native H value (AnswerNativeValue) and all DV fields
// stamped by GdDvPatcher are copied, so the deviation check sees the previous side exactly as the v01
// validator would. Malformed keys and section-header mismatches are already version-neutral records
// and pass through unchanged.
public static class GdV01ToV02Lift
{
    public static GdV02ParseResult Lift(GdV01ParseResult previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return new GdV02ParseResult(
            previous.Questions.Select(Lift).ToList(),
            previous.Malformed,
            previous.SectionHeaderMismatches);
    }

    public static GdV02Question Lift(GdV01Question q)
    {
        ArgumentNullException.ThrowIfNull(q);
        return new GdV02Question(
            RowNumber:      q.RowNumber,
            XrefId:         q.XrefId,
            OriginalText:   q.OriginalText,
            QuestionText:   q.QuestionText,
            SectionName:    q.SectionName,
            QuestionNumber: q.QuestionNumber,
            Answers:        q.Answers.Select(Lift).ToList())
        {
            TextRow = q.TextRow,
        };
    }

    public static GdV02Answer Lift(GdAnswer a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new GdV02Answer(
            AnswerId:                   a.AnswerId,
            AnchorRow:                  a.AnchorRow,
            PreviousAnswer:             a.PreviousAnswer,
            Answer:                     a.Answer,
            MaterialChange:             a.MaterialChange,
            HowExplanation:             null,   // column M does not exist in v01
            ProvidedBy:                 a.ProvidedBy,
            Explanations:               a.Explanations,
            AnswerDvType:               a.AnswerDvType,
            AnswerDvFormula:            a.AnswerDvFormula,
            AnswerDvOperator:           a.AnswerDvOperator,
            AnswerDvFormula2:           a.AnswerDvFormula2,
            MaterialChangeDvType:       a.MaterialChangeDvType,
            MaterialChangeDvFormula:    a.MaterialChangeDvFormula,
            MaterialChangeDvOperator:   a.MaterialChangeDvOperator,
            MaterialChangeDvFormula2:   a.MaterialChangeDvFormula2,
            AnswerDvListValues:         a.AnswerDvListValues,
            MaterialChangeDvListValues: a.MaterialChangeDvListValues,
            AnswerNativeValue:          a.AnswerNativeValue,
            RequestedType:              a.RequestedType);
    }
}
