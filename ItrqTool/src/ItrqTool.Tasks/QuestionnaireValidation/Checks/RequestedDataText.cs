namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

using ItrqTool.Tasks.QuestionnaireValidation.Findings;

// ── RequestedDataText — the RequestedData value of a finding ─────────────────
//
// RequestedData helps the checklist reader understand a finding:
//   - GD / RLQ question findings carry the source sheet's requested-type cell (F) as-is
//     (a blank requested type stays blank);
//   - findings about the requested explanations carry F plus the row's requested-explanation
//     cell (I), joined by a line break (Combine);
//   - everything else — sheets without a requested-type column (CLQ, RLE) and findings not about
//     one question — carries the emitter's not-applicable text (task parameter
//     requestedDataNotApplicable, default "N/A").

public static class RequestedDataText
{
    /// <summary>
    /// The RequestedData of a finding about <paramref name="question"/>: the selector's value when the
    /// profile supplied a selector (null = blank), otherwise the emitter's not-applicable text.
    /// </summary>
    public static string? Resolve<T>(Func<T, string?>? selector, T question, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        return selector is null ? emitter.RequestedDataNotApplicable : selector(question);
    }

    /// <summary>
    /// Joins the requested type and the requested explanation with a line break, each trimmed;
    /// blank parts are left out (a blank requested type gives the explanation alone). Null when both
    /// are blank.
    /// </summary>
    public static string? Combine(string? requestedType, string? requestedExplanation)
    {
        var parts = new[] { requestedType, requestedExplanation }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p!.Trim())
            .ToList();
        return parts.Count == 0 ? null : string.Join("\n", parts);
    }
}
