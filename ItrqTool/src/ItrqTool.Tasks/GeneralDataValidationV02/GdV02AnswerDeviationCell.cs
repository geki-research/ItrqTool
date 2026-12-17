using System.Globalization;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02AnswerDeviationCell — GD v02 fork of GdAnswerDeviationCell (type-only) ──
//
// Logic copied verbatim from the v01 class and retyped to GdV02Question / GdV02Answer (a sibling
// record of GdAnswer, not a subtype, so the v01 class cannot accept it). Behaviour, finding ids,
// messages and gates are identical to GdAnswerDeviationCell; see that file for the full design notes.

// Minimum-value gate (optional, default 0): a pair whose larger magnitude max(|cur|, |prev|) is below
// minimumValue (node parameter deviationMinimumValue) is skipped, so small numbers (2 → 4) do not flag.
public sealed class GdV02AnswerDeviationCell : IExtensionCheck<GdV02Question>
{
    private readonly Func<GdV02Answer, string?> _currentValue;
    private readonly Func<GdV02Answer, string?> _previousValue;
    private readonly Func<GdV02Answer, string?> _dvType;
    private readonly Func<GdV02Answer, string?> _providedBy;
    private readonly Func<GdV02Answer, object?>? _currentNative;
    private readonly Func<GdV02Answer, object?>? _previousNative;
    private readonly Func<GdV02Question, bool>? _hasMaterialChangeQuestion;
    private readonly string _column;
    private readonly double _threshold;
    private readonly double _minimumValue;
    private readonly string _deviationId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GdV02AnswerDeviationCell(
        Func<GdV02Answer, string?> currentValueSelector,
        Func<GdV02Answer, string?> previousValueSelector,
        Func<GdV02Answer, string?> dvTypeSelector,
        Func<GdV02Answer, string?> providedBySelector,
        string column,
        double threshold,
        FindingEvaluation deviationDefault = FindingEvaluation.Information,
        Func<GdV02Answer, object?>? currentNativeSelector = null,
        Func<GdV02Answer, object?>? previousNativeSelector = null,
        Func<GdV02Question, bool>? materialChangeQuestionGate = null,
        double minimumValue = 0)
    {
        _currentValue  = currentValueSelector  ?? throw new ArgumentNullException(nameof(currentValueSelector));
        _previousValue = previousValueSelector ?? throw new ArgumentNullException(nameof(previousValueSelector));
        _dvType        = dvTypeSelector        ?? throw new ArgumentNullException(nameof(dvTypeSelector));
        _providedBy    = providedBySelector    ?? throw new ArgumentNullException(nameof(providedBySelector));
        // Optional — null means "not wired", keeping the pure text-parse path byte-for-byte. GD
        // separates the current/previous VALUE selectors (unlike RLQ's single selector for both
        // sides), so the native selectors are PAIRED to match: each side resolves with its own.
        _currentNative  = currentNativeSelector;
        _previousNative = previousNativeSelector;
        // Optional — the questions whose answers have a material-change cell (L): the sections where L is
        // required (GdV02PerAnswerEmit.SectionsIn). Null or false: the message leaves the material-change sentence out.
        _hasMaterialChangeQuestion = materialChangeQuestionGate;
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column       = column;
        _threshold    = threshold;
        if (minimumValue < 0 || !double.IsFinite(minimumValue))
            throw new ArgumentOutOfRangeException(nameof(minimumValue), minimumValue, "minimumValue must be a finite number >= 0.");
        _minimumValue = minimumValue;
        _deviationId  = "cross-year.answer-deviation";
        _descriptors  = new[]
        {
            new FindingDescriptor(_deviationId, deviationDefault, ValidationCheck.Deviation,
                "The answer changed from the confidently-matched previous year by at least the configured relative (percentage) deviation threshold."),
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
            // Deviation needs template context (JoinedByXrefId) and a confident previous baseline
            // (Agree, surfaced via ToPrevious null counterparts). Both gates are satisfied together:
            // JoinedByXrefId skips AddedInResponse/MalformedKey; ToPrevious null-pair skip covers
            // non-Agree cross-year outcomes.
            if (aq.WithinYear != WithinYearJoin.JoinedByXrefId)
                continue;

            var cur = aq.Current;
            foreach (var pair in GdV02AnswerJoin.ToPrevious(aq))
            {
                if (pair.Counterpart is null)
                    continue;   // no previous counterpart (non-Agree cross-year) → skip

                var answer     = pair.Current;
                var prevAnswer = pair.Counterpart;

                // Numeric-only: the answer's DV type must be WholeNumber or Decimal.
                if (!IsNumericType(_dvType(answer)))
                    continue;

                var curS  = _currentValue(answer);
                var prevS = _previousValue(prevAnswer);

                // Present-gate: blank on either side is not a deviation finding.
                if (string.IsNullOrWhiteSpace(curS) || string.IsNullOrWhiteSpace(prevS))
                    continue;

                // Resolve-gate, PER SIDE: prefer the cell's own native double (via the matching
                // paired selector); fall back to the invariant text parse. Cannot compute a
                // deviation unless BOTH sides resolve. Per-side (not all-or-nothing) mirrors
                // CrossYearDeviationCell<T>: native is the workbook's own typed value, text a lossy
                // rendering of it, so per-side is strictly more correct in the mixed-rendering case.
                if (!TryResolve(_currentNative, answer, curS, out var curVal)
                    || !TryResolve(_previousNative, prevAnswer, prevS, out var prevVal))
                    continue;

                // Minimum-value gate (deviationMinimumValue): below the configured magnitude the relative change is
                // not evaluated — only when the LARGER of |current| and |previous| reaches the minimum (inclusive).
                // Uses the resolved numbers (native-first), as the deviation itself does. 0 = no minimum.
                if (Math.Max(Math.Abs(curVal), Math.Abs(prevVal)) < _minimumValue)
                    continue;

                // Zero-base gate: relative change undefined when previous is zero.
                if (prevVal == 0)
                    continue;

                // RELATIVE deviation: |cur - prev| / |prev|. >= is inclusive.
                var relChange = Math.Abs(curVal - prevVal) / Math.Abs(prevVal);
                if (relChange >= _threshold)
                {
                    var cell = GdV02PerAnswerEmit.CellAddress(_column, answer);
                    findings.Add(emitter.Emit(_deviationId,
                        cell, cur.QuestionNumber, cur.QuestionText,
                        requestedData: answer.RequestedType, providedBy: _providedBy(answer),
                        DeviationMessages.SignificantRelativeChange(
                            cell, curS!, prevS!,
                            hasMaterialChangeQuestion: _hasMaterialChangeQuestion?.Invoke(cur) ?? false,
                            materialChange: answer.MaterialChange)));
                }
            }
        }
        return findings;
    }

    // WholeNumber / Decimal only (OrdinalIgnoreCase). Date/Time excluded by design (BL-022).
    // Duplicated verbatim from CrossYearDeviationCell<T> — do NOT extract (lesson B2).
    private static bool IsNumericType(string? dvType) =>
        string.Equals(dvType, "WholeNumber", StringComparison.OrdinalIgnoreCase)
        || string.Equals(dvType, "Decimal", StringComparison.OrdinalIgnoreCase);

    // Resolves ONE side to a comparable double: the cell's native value (via the side's paired
    // selector) when it is a finite double, else the invariant text parse. Returns false only when
    // NEITHER yields a number. This wrapper is the ONLY intended divergence from
    // CrossYearDeviationCell<T>: RLQ threads a single _native selector for both sides, GD passes the
    // matching paired selector per side. The IsFinite guard is mandatory — a NaN/∞ native must fall
    // through to the text parse rather than poison relChange.
    private static bool TryResolve(Func<GdV02Answer, object?>? native, GdV02Answer record, string? text, out double value)
    {
        if (native?.Invoke(record) is double n && double.IsFinite(n))
        {
            value = n;
            return true;
        }
        return TryParseInvariant(text, out value);
    }

    // LOCAL invariant numeric parse (no DvConformanceEvaluator dependency). Float + thousands,
    // invariant culture — the same invariant-numeric convention the evaluator uses for bounds.
    // Duplicated verbatim from CrossYearDeviationCell<T> — do NOT extract (lesson B2).
    private static bool TryParseInvariant(string? raw, out double value) =>
        double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture, out value);
}
