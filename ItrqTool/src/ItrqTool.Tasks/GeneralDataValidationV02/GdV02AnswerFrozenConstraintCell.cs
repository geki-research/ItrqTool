using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.Shared;   // DvComparer

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02AnswerFrozenConstraintCell — GD v02 fork of GdAnswerFrozenConstraintCell (type-only) ──
//
// Logic copied verbatim from the v01 class and retyped to GdV02Question / GdV02Answer (a sibling
// record of GdAnswer, not a subtype, so the v01 class cannot accept it). Behaviour, finding ids,
// messages and gates are identical to GdAnswerFrozenConstraintCell; see that file for the full design notes.

public sealed class GdV02AnswerFrozenConstraintCell : IExtensionCheck<GdV02Question>
{
    private readonly Func<GdV02Answer, string?> _dvType;
    private readonly Func<GdV02Answer, string?> _dvOp;
    private readonly Func<GdV02Answer, string?> _dvFormula;
    private readonly Func<GdV02Answer, string?> _dvFormula2;
    private readonly string _column;
    private readonly string _ruleChangedId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GdV02AnswerFrozenConstraintCell(
        Func<GdV02Answer, string?> dvTypeSelector,
        Func<GdV02Answer, string?> dvOperatorSelector,
        Func<GdV02Answer, string?> dvFormulaSelector,
        Func<GdV02Answer, string?> dvFormula2Selector,
        string role,
        string column,
        FindingEvaluation ruleChangedDefault = FindingEvaluation.Error)
    {
        _dvType = dvTypeSelector ?? throw new ArgumentNullException(nameof(dvTypeSelector));
        _dvOp = dvOperatorSelector ?? throw new ArgumentNullException(nameof(dvOperatorSelector));
        _dvFormula = dvFormulaSelector ?? throw new ArgumentNullException(nameof(dvFormulaSelector));
        _dvFormula2 = dvFormula2Selector ?? throw new ArgumentNullException(nameof(dvFormula2Selector));
        if (string.IsNullOrWhiteSpace(role)) throw new ArgumentException("role must be non-empty.", nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _ruleChangedId = $"constraint.{role}.validation-rule-changed";
        _descriptors = new[]
        {
            new FindingDescriptor(_ruleChangedId, ruleChangedDefault, ValidationCheck.FrozenConstraint,
                "The data-validation rule on the answer cell differs from the empty template; the constraint was altered."),
        };
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GdV02Question> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            // Frozen-constraint needs a template side → only JoinedByXrefId rows.
            // (This single gate also skips AddedInResponse and NotEvaluatedMalformedKey.)
            if (aq.WithinYear != WithinYearJoin.JoinedByXrefId)
                continue;

            var cur = aq.Current;
            foreach (var pair in GdV02AnswerJoin.ToTemplate(aq))
            {
                var tmpl = pair.Counterpart;
                if (tmpl is null) continue;   // current answer with no template counterpart by AnswerId

                var ans = pair.Current;
                if (DvComparer.IsDvChangedFull(
                        _dvType(tmpl), _dvOp(tmpl), _dvFormula(tmpl), _dvFormula2(tmpl),
                        _dvType(ans),  _dvOp(ans),  _dvFormula(ans),  _dvFormula2(ans)))
                {
                    var cell = GdV02PerAnswerEmit.CellAddress(_column, ans);
                    findings.Add(emitter.Emit(_ruleChangedId,
                        cell, cur.QuestionNumber, cur.QuestionText,
                        requestedData: ans.RequestedType, providedBy: ans.ProvidedBy,
                        DvRuleMessages.RuleChanged(cell, Rule(ans), Rule(tmpl))));
                }
            }
        }
        return findings;
    }

    private DvRule Rule(GdV02Answer answer) =>
        new(_dvType(answer), _dvOp(answer), _dvFormula(answer), _dvFormula2(answer));
}
