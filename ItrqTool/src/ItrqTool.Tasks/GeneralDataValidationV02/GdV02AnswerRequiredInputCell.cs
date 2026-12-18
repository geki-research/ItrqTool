using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02AnswerRequiredInputCell — GD v02 fork of GdAnswerRequiredInputCell (type-only) ──
//
// Logic copied verbatim from the v01 class and retyped to GdV02Question / GdV02Answer (a sibling
// record of GdAnswer, not a subtype, so the v01 class cannot accept it). Behaviour, finding ids,
// messages and gates are identical to GdAnswerRequiredInputCell; see that file for the full design notes.

public sealed class GdV02AnswerRequiredInputCell : IExtensionCheck<GdV02Question>
{
    private readonly Func<GdV02Answer, string?> _value;
    private readonly Func<GdV02Answer, string?> _providedBy;
    private readonly string _column;
    private readonly string _missingId;
    private readonly Func<GdV02Question, bool> _sectionGate;
    private readonly IReadOnlySet<string>? _allowedEmptyAnswers;
    private readonly string _missingMessage;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GdV02AnswerRequiredInputCell(
        Func<GdV02Answer, string?> valueSelector,
        Func<GdV02Answer, string?> providedBySelector,
        string role,
        string column,
        Func<GdV02Question, bool> sectionGate,
        FindingEvaluation missingDefault = FindingEvaluation.Error,
        IReadOnlySet<string>? allowedEmptyAnswers = null,
        string? missingMessage = null)
    {
        _value      = valueSelector      ?? throw new ArgumentNullException(nameof(valueSelector));
        _providedBy = providedBySelector ?? throw new ArgumentNullException(nameof(providedBySelector));
        if (string.IsNullOrWhiteSpace(role))   throw new ArgumentException("role must be non-empty.",   nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column      = column;
        _sectionGate = sectionGate ?? throw new ArgumentNullException(nameof(sectionGate));
        _missingId   = $"input-cell.{role}.missing";
        // Answers the allowed-empty list names (AllowedEmptyAnswerList keys) may leave this cell blank;
        // null = none (the shipped behaviour).
        _allowedEmptyAnswers = allowedEmptyAnswers;
        // Fixed finding message; null keeps "Missing data." (the material-change role passes
        // InputCellMessages.MaterialChangeMissing).
        _missingMessage = missingMessage ?? "Missing data.";
        _descriptors = new[]
        {
            new FindingDescriptor(_missingId, missingDefault, ValidationCheck.MissingResponse,
                "A required input cell is empty; the value was not provided."),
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
            if (!_sectionGate(cur))
                continue;

            foreach (var answer in cur.Answers)
            {
                if (string.IsNullOrWhiteSpace(_value(answer))
                    && !(_allowedEmptyAnswers?.Contains(AllowedEmptyAnswerList.AnswerKey(cur.XrefId, answer.AnswerId)) ?? false))
                {
                    var cell = GdV02PerAnswerEmit.CellAddress(_column, answer);
                    findings.Add(emitter.Emit(_missingId,
                        cell, cur.QuestionNumber, cur.QuestionText,
                        requestedData: answer.RequestedType, providedBy: _providedBy(answer),
                        _missingMessage));
                }
            }
        }
        return findings;
    }
}
