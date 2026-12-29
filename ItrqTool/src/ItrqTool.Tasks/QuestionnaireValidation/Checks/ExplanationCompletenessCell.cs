namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

// ── ExplanationCompletenessCell<T> — per-row explanation-completeness check (finding 6b) ──
//
// Generic over any IAlignmentIdentity question type. A neutral selector projects the
// question's per-row explanation data into ExplanationRowViews so the check is decoupled
// from any specific question record (RLQ v01, v02, GD, …).
//
// Per-row rule: if the request (Requested) is non-blank AND the current explanation
// (Current) is blank → emit one finding at the current-explanation column on that row's
// ACTUAL worksheet row (ExplanationRowView.RowNumber). A complete row (Current present),
// a row with no request (Requested blank), and an all-blank triplet all pass silently.
//
// The template decides (user decision 2026-12-28): the requested explanation is the auditor's text, so with a
// templateRequestsSelector the request is read from the template's row of the same Key. A cleared request in the
// response then no longer hides a missing explanation. Only a row the template does not have (an added question,
// answer or row) is judged by the response's own request.
//
// Input-only: like RequiredInputCellAnyValue this is an input-validity check needing no
// cross-year baseline, so it mirrors that gate exactly — it runs on every
// aligned row except NotEvaluatedMalformedKey rows (covered by the structure sweep).
//
// RequestedData: the requested type (F) and this row's requested explanation (I), joined by a
// line break (RequestedDataText.Combine) — the check is about the requested explanation, so it
// carries I in addition to F.
//
// Id: input-cell.explanation.incomplete (ValidationCheck.MissingResponse), default Error —
// parity with CLQ's explanation-missing (Strengths/Weaknesses) findings. The single role-fixed
// id must be unique across the assembled catalogue (the catalogue throws on duplicate ids).

public sealed class ExplanationCompletenessCell<T> : IExtensionCheck<T> where T : class, IAlignmentIdentity
{
    private readonly Func<T, IEnumerable<ExplanationRowView>> _explanationRowsSelector;
    private readonly Func<T, IEnumerable<(string? Key, string? Requested)>>? _templateRequests;
    private readonly string _column;
    private readonly string _incompleteId;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public ExplanationCompletenessCell(
        Func<T, IEnumerable<ExplanationRowView>> explanationRowsSelector,
        string column,
        FindingEvaluation incompleteDefault = FindingEvaluation.Error,
        Func<T, IEnumerable<(string? Key, string? Requested)>>? templateRequestsSelector = null)
    {
        ArgumentNullException.ThrowIfNull(explanationRowsSelector);
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _explanationRowsSelector = explanationRowsSelector;
        _templateRequests = templateRequestsSelector;
        _column = column;
        _incompleteId = "input-cell.explanation.incomplete";
        _descriptors = new[]
        {
            new FindingDescriptor(_incompleteId, incompleteDefault, ValidationCheck.MissingResponse,
                "An explanation was requested but the current explanation is missing."),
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
            // Mirror RequiredInputCellAnyValue's gate: malformed-key rows are covered by the
            // structure sweep; input-validity needs no template, so it runs on every other row.
            if (aq.WithinYear == WithinYearJoin.NotEvaluatedMalformedKey)
                continue;

            var cur = aq.Current;
            var templateRequests = TemplateRequests(aq.TemplateMatch);
            foreach (var v in _explanationRowsSelector(cur))
            {
                var requested = v.Key is not null && templateRequests.TryGetValue(v.Key, out var t) ? t : v.Requested;
                // A request (requested) present but the current explanation (Current) blank → one finding at {column}{row}.
                if (!string.IsNullOrWhiteSpace(requested)
                    && string.IsNullOrWhiteSpace(v.Current))
                {
                    findings.Add(emitter.Emit(_incompleteId,
                        $"{_column}{v.RowNumber}", cur.QuestionNumber, cur.QuestionText,
                        requestedData: RequestedDataText.Combine(v.RequestedType, requested), providedBy: v.ProvidedBy,
                        $"An explanation was requested but the current explanation at " +
                        $"{_column}{v.RowNumber} is missing."));
                }
            }
        }
        return findings;
    }

    private Dictionary<string, string?> TemplateRequests(T? template)
    {
        var byKey = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (template is not null && _templateRequests is not null)
            foreach (var (key, requested) in _templateRequests(template))
                if (key is not null)
                    byKey.TryAdd(key, requested);   // keys are unique within a question; first wins is defensive
        return byKey;
    }
}
