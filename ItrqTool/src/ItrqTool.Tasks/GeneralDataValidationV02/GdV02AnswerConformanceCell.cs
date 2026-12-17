using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02AnswerConformanceCell — GD v02 fork of GdAnswerConformanceCell (type-only) ──
//
// Logic copied verbatim from the v01 class and retyped to GdV02Question / GdV02Answer (a sibling
// record of GdAnswer, not a subtype, so the v01 class cannot accept it). Behaviour, finding ids,
// messages and gates are identical to GdAnswerConformanceCell; see that file for the full design notes.

public sealed class GdV02AnswerConformanceCell : IExtensionCheck<GdV02Question>
{
    private readonly Func<GdV02Answer, string?> _value;
    private readonly Func<GdV02Answer, string?> _dvType;
    private readonly Func<GdV02Answer, string?> _dvOp;
    private readonly Func<GdV02Answer, string?> _dvFormula;
    private readonly Func<GdV02Answer, string?> _dvFormula2;
    private readonly Func<GdV02Answer, IReadOnlyList<string>?> _listValues;
    private readonly Func<GdV02Answer, string?> _providedBy;
    private readonly Func<GdV02Answer, object?>? _native;
    private readonly string _column;
    private readonly string _notConformantId;
    private readonly string _unresolvableId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GdV02AnswerConformanceCell(
        Func<GdV02Answer, string?> valueSelector,
        Func<GdV02Answer, string?> dvTypeSelector,
        Func<GdV02Answer, string?> dvOperatorSelector,
        Func<GdV02Answer, string?> dvFormulaSelector,
        Func<GdV02Answer, string?> dvFormula2Selector,
        Func<GdV02Answer, IReadOnlyList<string>?> listValuesSelector,
        Func<GdV02Answer, string?> providedBySelector,
        string role,
        string column,
        FindingEvaluation notConformantDefault = FindingEvaluation.Error,
        FindingEvaluation unresolvableDefault  = FindingEvaluation.Error,
        Func<GdV02Answer, object?>? nativeSelector = null)
    {
        _value      = valueSelector      ?? throw new ArgumentNullException(nameof(valueSelector));
        _dvType     = dvTypeSelector     ?? throw new ArgumentNullException(nameof(dvTypeSelector));
        _dvOp       = dvOperatorSelector ?? throw new ArgumentNullException(nameof(dvOperatorSelector));
        _dvFormula  = dvFormulaSelector  ?? throw new ArgumentNullException(nameof(dvFormulaSelector));
        _dvFormula2 = dvFormula2Selector ?? throw new ArgumentNullException(nameof(dvFormula2Selector));
        _listValues = listValuesSelector ?? throw new ArgumentNullException(nameof(listValuesSelector));
        _providedBy = providedBySelector ?? throw new ArgumentNullException(nameof(providedBySelector));
        _native     = nativeSelector;   // optional — null keeps the invariant text-parse path byte-for-byte
        if (string.IsNullOrWhiteSpace(role))   throw new ArgumentException("role must be non-empty.",   nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column           = column;
        _notConformantId  = $"input-cell.{role}.not-conformant";
        _unresolvableId   = $"input-cell.{role}.dv-vocabulary-unresolvable";
        _descriptors = new[]
        {
            new FindingDescriptor(_notConformantId, notConformantDefault, ValidationCheck.InputConformance,
                "The provided value does not conform to the data-validation rule defined on the empty template."),
            new FindingDescriptor(_unresolvableId, unresolvableDefault, ValidationCheck.InputConformance,
                "The data-validation controlled vocabulary defined on the empty template could not be resolved; conformance was not checked."),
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
            var cur = aq.Current;
            // One pair per current answer, in order; the template counterpart only feeds the
            // message (the check itself uses the response's own rule).
            foreach (var pair in GdV02AnswerJoin.ToTemplate(aq))
            {
                var answer = pair.Current;
                var value = _value(answer);
                // Present-gate: blank is RequiredInputCell's territory, never double-reported here.
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                // Native (when wired) is read from the SAME answer as the text value — the two are
                // the same cell rendered two ways. Passed independently as sourceNative; the text
                // argument is never a re-stringify of it.
                var result = DvConformanceEvaluator.Evaluate(
                    value!,
                    _dvType(answer), _dvOp(answer), _dvFormula(answer), _dvFormula2(answer),
                    _listValues(answer),
                    _native?.Invoke(answer));

                if (result == DvConformanceResult.NotConformant)
                {
                    var cell = GdV02PerAnswerEmit.CellAddress(_column, answer);
                    findings.Add(emitter.Emit(_notConformantId,
                        cell, cur.QuestionNumber, cur.QuestionText,
                        requestedData: answer.RequestedType, providedBy: _providedBy(answer),
                        DvRuleMessages.NotConformant(value!, cell, Rule(answer),
                            pair.Counterpart is null ? null : Rule(pair.Counterpart))));
                }
                else if (result == DvConformanceResult.UnresolvableList)
                {
                    var cell = GdV02PerAnswerEmit.CellAddress(_column, answer);
                    findings.Add(emitter.Emit(_unresolvableId,
                        cell, cur.QuestionNumber, cur.QuestionText,
                        requestedData: answer.RequestedType, providedBy: _providedBy(answer),
                        $"The data-validation controlled vocabulary for {cell} could not be resolved from the empty template; conformance was not checked."));
                }
            }
        }
        return findings;
    }

    private DvRule Rule(GdV02Answer answer) =>
        new(_dvType(answer), _dvOp(answer), _dvFormula(answer), _dvFormula2(answer), _listValues(answer));
}
