using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

/// <summary>
/// Builds the RLE v01 <see cref="ValidationPipelineProfile{T}"/> from the CURRENT structure file.
/// The task reads, gates and aligns itself (<see cref="RleReader"/>, <see cref="RleDomainHeaderGate"/>,
/// <see cref="RleAligner"/>) and enters the pipeline at
/// <see cref="ValidationPipeline.RunFromAlignedGated{T}"/>, so the parsing members are inert:
/// RecordFactory throws, DvRoles is empty, the layout lists no sections. Checks on the current
/// response, all addressed at the domain's answer row:
/// <list type="bullet">
/// <item>G required (<c>input-cell.answer.missing</c>), G conforms to the template's DV
///   (<c>input-cell.answer.not-conformant</c> / <c>.dv-vocabulary-unresolvable</c>), G's DV equals the
///   template's (<c>constraint.answer.validation-rule-changed</c>);</item>
/// <item>H required (<c>input-cell.explanation.missing</c>);</item>
/// <item>G differs from last year's G for the same domain (<c>cross-year.answer-changed</c>, Information).</item>
/// </list>
/// E/F (carried forward) and K (provided-by, finding metadata only) are not checked.
/// </summary>
public static class RleV01Profile
{
    /// <summary>Message of both <c>input-cell.{answer,explanation}.missing</c> findings.</summary>
    public const string MissingData = "Missing data.";

    public static ValidationPipelineProfile<RleQuestion> Build(RleStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        var c = structure.Columns!;
        var answer = c.Answer!.Column!.ToUpperInvariant();
        var explanation = c.Explanation!.Column!.ToUpperInvariant();

        return new ValidationPipelineProfile<RleQuestion>(
            SheetName: structure.SheetName!,
            Layout: new QuestionnaireLayout(c.Domain!.Column!.ToUpperInvariant(), [], []),
            RecordFactory: _ => throw new InvalidOperationException(
                "RLE reads with RleReader; RecordFactory is not used"),
            DvRoles: [],
            // The domain-header gate runs pre-align in the task; its descriptor is registered here only
            // so the catalogue knows the id (and SeverityOverrides may target it).
            BaselineDescriptors: [RleDomainHeaderGate.Descriptor],
            RunBaseline: (alignment, emitter) => [],
            Extensions:
            [
                new RequiredInputCellAnyValue<RleQuestion>(
                    valueSelector:      q => q.Answer,
                    providedBySelector: q => q.ProvidedBy,
                    role:               "answer",
                    column:             answer,
                    missingMessage:     MissingData),
                new DvConformanceCell<RleQuestion>(
                    valueSelector:      q => q.Answer,
                    dvTypeSelector:     q => q.AnswerDvType,
                    dvOperatorSelector: q => q.AnswerDvOperator,
                    dvFormulaSelector:  q => q.AnswerDvFormula,
                    dvFormula2Selector: q => q.AnswerDvFormula2,
                    listValuesSelector: q => q.AnswerDvListValues,
                    providedBySelector: q => q.ProvidedBy,
                    role:               "answer",
                    column:             answer,
                    nativeSelector:     q => q.AnswerNativeValue,
                    describeRules:      true),
                new FrozenConstraintCell<RleQuestion>(
                    dvTypeSelector:     q => q.AnswerDvType,
                    dvOperatorSelector: q => q.AnswerDvOperator,
                    dvFormulaSelector:  q => q.AnswerDvFormula,
                    dvFormula2Selector: q => q.AnswerDvFormula2,
                    providedBySelector: q => q.ProvidedBy,
                    role:               "answer",
                    column:             answer,
                    describeRules:      true),
                new RequiredInputCellAnyValue<RleQuestion>(
                    valueSelector:      q => q.Explanation,
                    providedBySelector: q => q.ProvidedBy,
                    role:               "explanation",
                    column:             explanation,
                    missingMessage:     MissingData),
                new RleAnswerChangedCell(answer),
            ]);
    }
}
