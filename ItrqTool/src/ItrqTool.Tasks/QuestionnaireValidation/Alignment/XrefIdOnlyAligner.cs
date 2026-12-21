namespace ItrqTool.Tasks.QuestionnaireValidation.Alignment;

// ── XrefIdOnlyAligner — alignment that matches the years by XrefId only ──
//
// Within-year (current vs template), removed questions and malformed keys: AlignmentEngine's, unchanged.
//
// Cross-year (current vs previous): the XrefId ONLY (PO decisions 2026-12-21, as GD v02 with a v01 previous
// year). A question whose XrefId exists in the previous year is the same question whatever its wording, so
// the outcome is Agree (PreviousMatch = that question) or Neither. The engine's textual matcher, which would
// turn a reworded question resembling another one into XrefIdConflict and so skip its cross-year checks, has
// no say here. Whether an id still means the same question is the identity check task's concern.
//
// Used by every CLQ validation task (ValidationPipelineProfile.CrossYearByXrefIdOnly) and by
// RiskLevelQuestionValidation_v02_prev_v01 (via RlqV02IdAligner). RiskLevelQuestionValidation_v01 / _v02 keep the
// engine's text-and-key matching.
public static class XrefIdOnlyAligner
{
    public static AlignmentResult<T> Align<T>(
        IReadOnlyList<T> currentResponse,
        IReadOnlyList<T> emptyTemplate,
        IReadOnlyList<T> previousResponse)
        where T : class, IAlignmentIdentity
    {
        ArgumentNullException.ThrowIfNull(currentResponse);
        ArgumentNullException.ThrowIfNull(emptyTemplate);
        ArgumentNullException.ThrowIfNull(previousResponse);

        // Without a previous year the engine has nothing to match textually, so its similarity matrix (every current
        // wording against every previous one, most of the run time for a full CLQ sheet) is never computed. Likewise the
        // second call only classifies the previous year's keys.
        var withinYear        = AlignmentEngine.Align(currentResponse, emptyTemplate, Array.Empty<T>());
        var previousMalformed = AlignmentEngine.Align(Array.Empty<T>(), Array.Empty<T>(), previousResponse).MalformedKeys;

        var malformedRows  = previousMalformed.Select(k => k.RowNumber).ToHashSet();
        var previousByXref = previousResponse
            .Where(q => !malformedRows.Contains(q.RowNumber))
            .ToDictionary(q => q.XrefId!, StringComparer.Ordinal);

        return withinYear with
        {
            Aligned       = withinYear.Aligned.Select(q => MatchByXrefId(q, previousByXref)).ToList(),
            MalformedKeys = [.. withinYear.MalformedKeys, .. previousMalformed],
        };
    }

    private static AlignedQuestion<T> MatchByXrefId<T>(AlignedQuestion<T> q, Dictionary<string, T> previousByXref)
        where T : class, IAlignmentIdentity
    {
        if (q.CrossYear == CrossYearOutcome.NotEvaluatedMalformedKey)
            return q;

        var previous = previousByXref.GetValueOrDefault(q.Current.XrefId!);
        return q with
        {
            CrossYear         = previous is null ? CrossYearOutcome.Neither : CrossYearOutcome.Agree,
            PreviousMatch     = previous,
            XrefIdCounterpart = previous,
        };
    }
}
