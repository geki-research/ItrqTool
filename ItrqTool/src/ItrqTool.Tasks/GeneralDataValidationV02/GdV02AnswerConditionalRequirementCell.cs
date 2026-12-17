using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02AnswerConditionalRequirementCell — per-ANSWER conditional-presence check ──
//
// The GD per-answer twin of the core ConditionalRequirement<T>, which works at question grain (one
// selector per question, address {column}{question row}) and so cannot address the N answers of a
// GD question. Same rule, same id, same message shape: the TARGET cell must not be blank when the
// TRIGGER cell holds a value from a CONFIG-SUPPLIED set. Both cells are current-year cells of the same
// answer, at its AnchorRow (merged once-per-answer cells).
//
// Used once in GdV02Profile (GD v02 Rule 1, mirroring RLQ-v02): target = HowExplanation (M), trigger =
// MaterialChange (L), triggers = config.MaterialChangeExplanationTriggers. No section gate: the trigger
// value itself is the gate (an answer whose L is blank or not a trigger never fires).
//
// Gate: skips NotEvaluatedMalformedKey rows (mirrors ConditionalRequirement<T>); JoinedByXrefId and
// AddedInResponse rows are both evaluated — no template or previous counterpart is consulted.
// Trigger comparison: trim-both, StringComparison.Ordinal, case-sensitive; a blank trigger never fires.
// Target: string.IsNullOrWhiteSpace counts as missing.
//
// Id is role-templated: input-cell.{role}.conditionally-required-missing (ValidationCheck
// .ConditionalRequirement, Error default). CellAddresses = the TARGET cell; the trigger cell and its
// value appear in CheckResult.
public sealed class GdV02AnswerConditionalRequirementCell : IExtensionCheck<GdV02Question>
{
    private readonly Func<GdV02Answer, string?> _target;
    private readonly Func<GdV02Answer, string?> _trigger;
    private readonly Func<GdV02Answer, string?> _providedBy;
    private readonly string _targetColumn;
    private readonly string _triggerColumn;
    private readonly IReadOnlyList<string> _triggerValues;
    private readonly string _missingId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GdV02AnswerConditionalRequirementCell(
        Func<GdV02Answer, string?> targetValueSelector,
        Func<GdV02Answer, string?> triggerValueSelector,
        Func<GdV02Answer, string?> providedBySelector,
        string role,
        string targetColumn,
        string triggerColumn,
        IReadOnlyList<string> triggerValues,
        FindingEvaluation missingDefault = FindingEvaluation.Error)
    {
        _target     = targetValueSelector  ?? throw new ArgumentNullException(nameof(targetValueSelector));
        _trigger    = triggerValueSelector ?? throw new ArgumentNullException(nameof(triggerValueSelector));
        _providedBy = providedBySelector   ?? throw new ArgumentNullException(nameof(providedBySelector));
        if (string.IsNullOrWhiteSpace(role))          throw new ArgumentException("role must be non-empty.",          nameof(role));
        if (string.IsNullOrWhiteSpace(targetColumn))  throw new ArgumentException("targetColumn must be non-empty.",  nameof(targetColumn));
        if (string.IsNullOrWhiteSpace(triggerColumn)) throw new ArgumentException("triggerColumn must be non-empty.", nameof(triggerColumn));
        _triggerValues = triggerValues ?? throw new ArgumentNullException(nameof(triggerValues));
        _targetColumn  = targetColumn;
        _triggerColumn = triggerColumn;
        _missingId     = $"input-cell.{role}.conditionally-required-missing";
        _descriptors   = new[]
        {
            new FindingDescriptor(_missingId, missingDefault, ValidationCheck.ConditionalRequirement,
                "A cell that is required when a related trigger cell holds a configured value is empty."),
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
            if (aq.WithinYear == WithinYearJoin.NotEvaluatedMalformedKey)
                continue;

            var cur = aq.Current;
            foreach (var answer in cur.Answers)
            {
                var trigger = _trigger(answer);
                if (string.IsNullOrWhiteSpace(trigger))
                    continue;

                var triggerTrimmed = trigger.Trim();
                if (!_triggerValues.Any(v => string.Equals(v?.Trim(), triggerTrimmed, StringComparison.Ordinal)))
                    continue;

                if (!string.IsNullOrWhiteSpace(_target(answer)))
                    continue;

                var targetCell  = GdV02PerAnswerEmit.CellAddress(_targetColumn, answer);
                var triggerCell = GdV02PerAnswerEmit.CellAddress(_triggerColumn, answer);
                findings.Add(emitter.Emit(_missingId,
                    targetCell, cur.QuestionNumber, cur.QuestionText,
                    requestedData: answer.RequestedType, providedBy: _providedBy(answer),
                    $"{targetCell} is required because {triggerCell} is '{trigger}', but it is blank."));
            }
        }
        return findings;
    }
}
