namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;

// ── CrossYearDeviationCell<T> — cross-year numeric-answer deviation primitive (finding 6a) ──
//
// Sheet-agnostic extension check: a confidently-matched answer whose NUMERIC value moved from the
// previous-year answer by at least the configured RELATIVE (percentage) threshold is flagged. This
// is the first RLQ consumer of the cross-year arm; it mirrors CLQ_v01's AnswerDeviation, generalised
// off the answer column to any role/column and made type-aware (the answer's DV type decides whether
// a numeric comparison even applies).
//
// Gate: cross-year deviation is judged against the previous-RESPONSE match, so only Agree rows are
// evaluated — AlignedQuestion<T>.PreviousMatch is non-null IFF CrossYear == Agree. Every other
// outcome (XrefIdConflict / NewXrefIdWithLookalike / SameXrefIdTextDiverged / Neither /
// NotEvaluatedMalformedKey) is skipped: no confident baseline, no deviation.
//
// Numeric-only: the comparison runs ONLY when the answer's DV type is WholeNumber or Decimal
// (read from the TEMPLATE match's frozen DV, falling back to the current's). List / Text / Date /
// Time / AnyValue / Custom / no-type are skipped — Date is deliberately out of scope here (BL-022).
//
// Present-gate + resolve-gate: a blank current or previous answer is skipped (missing-answer is
// finding 1's territory); a side that resolves to no number at all is skipped (cannot compute a
// deviation — never a false positive). Each side resolves INDEPENDENTLY: the cell's native double
// when one is present and finite, else its text; see AnswerDeviation, which GD shares.
//
// Zero-base gate: a previous-year answer of 0 is skipped — a relative change has no percentage base.
//
// Minimum-value gate (optional, minimumValue ≥ 0, default 0): a pair is skipped when the larger of |current| and
// |previous| is below minimumValue (node parameter deviationMinimumValue), so small numbers (2 → 4) do not flag.
//
// Emits ONLY when both sides parse, prev != 0, and |cur - prev| / |prev| >= threshold (the threshold
// is a FRACTION; >= is inclusive, a rounding error of the double doesn't decide; an unchanged answer never
// flags, also with threshold 0). Id: cross-year.answer-deviation (ValidationCheck.Deviation),
// Information by default (PO decision 2026-12-17). Each instantiated role must produce ids unique
// across the catalogue.
//
// Message: DeviationMessages.SignificantRelativeChange — current and previous value, then, when the
// profile wires materialChangeSelector (RLQ: column L), the current material-change answer.

public sealed class CrossYearDeviationCell<T> : IExtensionCheck<T> where T : class, IAlignmentIdentity
{
    private readonly Func<T, string?> _answer;
    private readonly Func<T, string?> _templateDvType;
    private readonly Func<T, string?> _currentDvType;
    private readonly Func<T, string?> _providedBy;
    private readonly Func<T, string?>? _requestedData;
    private readonly Func<T, object?>? _native;
    private readonly Func<T, string?>? _materialChange;
    private readonly string _column;
    private readonly double _threshold;
    private readonly double _minimumValue;
    private readonly string _deviationId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public CrossYearDeviationCell(
        Func<T, string?> answerSelector,
        Func<T, string?> templateDvTypeSelector,
        Func<T, string?> currentDvTypeSelector,
        Func<T, string?> providedBySelector,
        string role,
        string column,
        double threshold,
        FindingEvaluation deviationDefault = FindingEvaluation.Information,
        Func<T, object?>? nativeSelector = null,
        Func<T, string?>? requestedDataSelector = null,
        Func<T, string?>? materialChangeSelector = null,
        double minimumValue = 0)
    {
        _answer = answerSelector ?? throw new ArgumentNullException(nameof(answerSelector));
        _templateDvType = templateDvTypeSelector ?? throw new ArgumentNullException(nameof(templateDvTypeSelector));
        _currentDvType = currentDvTypeSelector ?? throw new ArgumentNullException(nameof(currentDvTypeSelector));
        _providedBy = providedBySelector ?? throw new ArgumentNullException(nameof(providedBySelector));
        _requestedData = requestedDataSelector;   // null → not applicable
        // Optional — null means "not wired", which keeps the pure text-parse path byte-for-byte.
        // ONE selector serves BOTH sides: cur and prev are the same record type, and the cell
        // already applies its single _answer selector to both.
        _native = nativeSelector;
        // Optional — null: the question has no material-change cell, so the message leaves that sentence out.
        _materialChange = materialChangeSelector;
        if (string.IsNullOrWhiteSpace(role)) throw new ArgumentException("role must be non-empty.", nameof(role));
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _threshold = threshold;
        if (minimumValue < 0 || !double.IsFinite(minimumValue))
            throw new ArgumentOutOfRangeException(nameof(minimumValue), minimumValue, "minimumValue must be a finite number >= 0.");
        _minimumValue = minimumValue;
        _deviationId = "cross-year.answer-deviation";
        _descriptors = new[]
        {
            new FindingDescriptor(_deviationId, deviationDefault, ValidationCheck.Deviation,
                "The answer changed from the confidently-matched previous year by at least the configured relative (percentage) deviation threshold."),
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
            // Deviation needs a confident previous-year baseline → only Agree rows.
            // (PreviousMatch is non-null IFF CrossYear == Agree.)
            if (aq.CrossYear != CrossYearOutcome.Agree)
                continue;

            var cur = aq.Current;
            var prev = aq.PreviousMatch!; // non-null IFF Agree

            // Numeric-only: the answer's DV type (template-frozen, current fallback) must be a
            // numeric type. List / Text / Date / Time / AnyValue / Custom / none → skip.
            // TemplateMatch is null when the row is Agree cross-year but AddedInResponse within-year
            // (no template side) — fall back to the current's own answer-DV type.
            var dvType = (aq.TemplateMatch is { } tmpl ? _templateDvType(tmpl) : null)
                         ?? _currentDvType(cur);
            if (!IsNumericType(dvType))
                continue;

            var curS = _answer(cur);
            var prevS = _answer(prev);

            // Present-gate: a blank on either side is finding 1's concern, never reported here.
            if (string.IsNullOrWhiteSpace(curS) || string.IsNullOrWhiteSpace(prevS))
                continue;

            // Resolve-gate, PER SIDE: prefer the cell's own native double; fall back to its text. Cannot compute a
            // deviation unless BOTH sides resolve. Per-side (not all-or-nothing) is deliberate: a correct native
            // operand is never given up because the other side has none.
            if (!AnswerDeviation.TryResolve(_native?.Invoke(cur), curS, out var curVal)
                || !AnswerDeviation.TryResolve(_native?.Invoke(prev), prevS, out var prevVal))
                continue;

            // Minimum-value gate (deviationMinimumValue): below the configured magnitude the relative change is
            // not evaluated — only when the LARGER of |current| and |previous| reaches the minimum (inclusive).
            // Uses the resolved numbers (native-first), as the deviation itself does. 0 = no minimum.
            if (Math.Max(Math.Abs(curVal), Math.Abs(prevVal)) < _minimumValue)
                continue;

            // No percentage base when the previous-year answer is zero: skip. A relative change is
            // undefined against a zero base — this covers prev=0/cur=0 (no change) AND prev=0/cur!=0
            // (no base to measure against), both per the settled spec.
            if (prevVal == 0)
                continue;

            if (AnswerDeviation.Reaches(curVal, prevVal, _threshold))
            {
                int row = cur.RowNumber;
                findings.Add(emitter.Emit(_deviationId,
                    $"{_column}{row}", cur.QuestionNumber, cur.QuestionText,
                    requestedData: RequestedDataText.Resolve(_requestedData, cur, emitter), providedBy: _providedBy(cur),
                    DeviationMessages.SignificantRelativeChange(
                        $"{_column}{row}", curS!, prevS!,
                        hasMaterialChangeQuestion: _materialChange is not null,
                        materialChange: _materialChange?.Invoke(cur))));
            }
        }
        return findings;
    }

    // WholeNumber / Decimal only (OrdinalIgnoreCase). Date/Time excluded by design (BL-022).
    private static bool IsNumericType(string? dvType) =>
        string.Equals(dvType, "WholeNumber", StringComparison.OrdinalIgnoreCase)
        || string.Equals(dvType, "Decimal", StringComparison.OrdinalIgnoreCase);
}
