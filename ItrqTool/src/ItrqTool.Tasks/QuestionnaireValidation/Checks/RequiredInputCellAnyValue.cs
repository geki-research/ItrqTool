namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

// ── RequiredInputCellAnyValue<T> — presence-only input primitive (any value accepted) ─
//
// Faithful subset of RequiredInputCell<T>: one descriptor, no allowed-set, no
// not-in-allowed-set branch. Fires solely on string.IsNullOrWhiteSpace (presence check).
//
// Name mirrors DV's "Any value" setting — value-validity/DV-conformance is a separate
// primitive. This one checks only that the cell is non-blank.
//
// Id is role-templated: input-cell.{role}.missing. Each instantiated role must produce
// ids unique across the assembled catalogue (the catalogue throws on duplicate ids).
//
// <see cref="Run"/> mirrors <see cref="RequiredInputCell{T}.Run"/>: iterates
// <see cref="AlignmentResult{T}.Aligned"/>, skips NotEvaluatedMalformedKey rows,
// emits once per blank cell. providedBySelector is attribution into the finding only.

public sealed class RequiredInputCellAnyValue<T> : IExtensionCheck<T>
    where T : class, IAlignmentIdentity
{
    private readonly Func<T, string?> _value;
    private readonly Func<T, string?> _providedBy;
    private readonly Func<T, string?>? _requestedData;
    private readonly string _column;
    private readonly string _missingId;
    private readonly string? _missingMessage;
    private readonly Func<T, bool>? _allowedBlank;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    /// <param name="allowedBlank">
    /// Optional: true for a question whose cell may stay blank (e.g. listed in an
    /// <see cref="Config.AllowedEmptyAnswerList"/>); a blank cell of such a question is not reported.
    /// Null = every blank cell is reported (the shipped behaviour).
    /// </param>
    public RequiredInputCellAnyValue(
        Func<T, string?> valueSelector,
        Func<T, string?> providedBySelector,
        string role,
        string column,
        FindingEvaluation missingDefault = FindingEvaluation.Error,
        string? missingMessage = null,
        Func<T, string?>? requestedDataSelector = null,
        Func<T, bool>? allowedBlank = null)
    {
        _allowedBlank = allowedBlank;
        _value = valueSelector ?? throw new ArgumentNullException(nameof(valueSelector));
        _providedBy = providedBySelector ?? throw new ArgumentNullException(nameof(providedBySelector));
        _requestedData = requestedDataSelector;   // null → not applicable
        if (string.IsNullOrWhiteSpace(role))   throw new ArgumentException("role must be non-empty.",   nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _missingId = $"input-cell.{role}.missing";
        // Optional fixed finding message (e.g. RLE's "Missing data (risk level)."); null keeps the default text.
        _missingMessage = missingMessage;
        _descriptors = new[]
        {
            new FindingDescriptor(_missingId, missingDefault, ValidationCheck.MissingResponse,
                "A required input cell is empty; the value was not provided."),
        };
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<T> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            // Malformed-key rows are covered by the structure sweep; skip all dependent
            // checks (mirrors ClqBaselineChecks and RequiredInputCell). Input-validity
            // needs no template, so it runs on every other row (both JoinedByXrefId
            // and AddedInResponse).
            if (aq.WithinYear == WithinYearJoin.NotEvaluatedMalformedKey)
                continue;

            var cur = aq.Current;
            int row = cur.RowNumber;
            var value = _value(cur);

            if (string.IsNullOrWhiteSpace(value) && _allowedBlank?.Invoke(cur) != true)
            {
                findings.Add(emitter.Emit(_missingId,
                    $"{_column}{row}", cur.QuestionNumber, cur.QuestionText,
                    requestedData: RequestedDataText.Resolve(_requestedData, cur, emitter), providedBy: _providedBy(cur),
                    _missingMessage ?? $"Required input cell {_column}{row} is empty; the value was not provided."));
            }
        }
        return findings;
    }
}
