using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

// ── RleAnswerChangedCell — the risk level differs from last year's ──
//
// For each domain the previous response also has (CrossYear Agree), a current answer that differs from
// the previous response's answer is reported — by default as Information: a changed self-assessment is
// legitimate, but the reviewer should see it. A risk level is an ordinal list value (1–4), not a
// quantity, so it is compared as text (trimmed, Ordinal), not by a relative deviation threshold.
// A blank answer on either side is skipped (a blank current answer is input-cell.answer.missing).
public sealed class RleAnswerChangedCell : IExtensionCheck<RleQuestion>
{
    public const string ChangedId = "cross-year.answer-changed";

    private readonly string _column;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public RleAnswerChangedCell(string column, FindingEvaluation changedDefault = FindingEvaluation.Information)
    {
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _descriptors =
        [
            new FindingDescriptor(ChangedId, changedDefault, ValidationCheck.Deviation,
                "The answer differs from the previous year's answer for the same domain."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<RleQuestion> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            if (aq.CrossYear != CrossYearOutcome.Agree)
                continue;

            var current = aq.Current.Answer?.Trim();
            var previous = aq.PreviousMatch!.Answer?.Trim();
            if (string.IsNullOrEmpty(current) || string.IsNullOrEmpty(previous))
                continue;
            if (string.Equals(current, previous, StringComparison.Ordinal))
                continue;

            var cell = $"{_column}{aq.Current.RowNumber}";
            findings.Add(emitter.Emit(ChangedId,
                cell, aq.Current.QuestionNumber, aq.Current.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: aq.Current.ProvidedBy,
                $"Answer at {cell} changed from {previous} (previous year) to {current}."));
        }
        return findings;
    }
}
