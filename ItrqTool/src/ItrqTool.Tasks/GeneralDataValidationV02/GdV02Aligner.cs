using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.GeneralDataValidationV02;

// ── GdV02Aligner ─────────────────────────────────────────────────────────────
//
// Alignment for GD v02 validation: the GdV01Aligner qid-join (no Hungarian matcher, no similarity
// matrix) over GdV02ParseResult. The previous result is a v01 response lifted by GdV01ToV02Lift.
//
// Within-year  : current vs template, qid-join — identical to GdV01Aligner.
// Cross-year   : current vs previous, qid (XrefId) ONLY — the qid carries identity, so a question
//                whose XrefId exists in the previous year is the SAME question whatever its wording
//                (PO decision: the auditor may reword questions between v01 and v02). Outcomes are
//                Agree (PreviousMatch = the previous question) or Neither. Unlike GdV01Aligner, the
//                text is never compared, so SameXrefIdTextDiverged is never produced.
// Malformed    : maps all three workbooks' GdMalformedXref lists to MalformedKey (1:1 Reason).
//
// Every question in a parse result has a valid, unique qid (the parser routes blank/duplicate/
// unparseable rows to Malformed), so the dictionary lookups are safe and duplicate-free.
// XrefIdConflict and NewXrefIdWithLookalike are structurally impossible without the matcher.
public static class GdV02Aligner
{
    public static AlignmentResult<GdV02Question> Align(
        GdV02ParseResult current,
        GdV02ParseResult template,
        GdV02ParseResult previous)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(previous);

        // ── Lookup tables ─────────────────────────────────────────────────
        var templateByQid = template.Questions
            .ToDictionary(q => q.XrefId!, StringComparer.Ordinal);
        var previousByQid = previous.Questions
            .ToDictionary(q => q.XrefId!, StringComparer.Ordinal);
        var currentQids   = current.Questions
            .Select(q => q.XrefId!)
            .ToHashSet(StringComparer.Ordinal);

        // ── Aligned (one per current question, input order) ───────────────
        var aligned = new List<AlignedQuestion<GdV02Question>>(current.Questions.Count);
        foreach (var q in current.Questions)
        {
            // Within-year
            WithinYearJoin withinYear;
            GdV02Question? templateMatch;
            bool rowShifted;
            bool textMismatched;

            if (templateByQid.TryGetValue(q.XrefId!, out var tq))
            {
                withinYear     = WithinYearJoin.JoinedByXrefId;
                templateMatch  = tq;
                rowShifted     = tq.RowNumber != q.RowNumber;
                textMismatched = !string.Equals(q.OriginalText, tq.OriginalText, StringComparison.Ordinal);
            }
            else
            {
                withinYear     = WithinYearJoin.AddedInResponse;
                templateMatch  = null;
                rowShifted     = false;
                textMismatched = false;
            }

            // Cross-year — XrefId only.
            var previousMatch = previousByQid.GetValueOrDefault(q.XrefId!);
            var crossYear     = previousMatch is null ? CrossYearOutcome.Neither : CrossYearOutcome.Agree;

            aligned.Add(new AlignedQuestion<GdV02Question>(
                Current:           q,
                WithinYear:        withinYear,
                TemplateMatch:     templateMatch,
                RowShifted:        rowShifted,
                TextMismatched:    textMismatched,
                CrossYear:         crossYear,
                PreviousMatch:     previousMatch,
                XrefIdCounterpart: previousMatch,
                MatcherCandidate:  null,
                MatcherBaseScore:  null));
        }

        // ── WithinYearRemoved (template questions absent from current, template order) ──
        var withinYearRemoved = template.Questions
            .Where(q => !currentQids.Contains(q.XrefId!))
            .ToList();

        // ── Malformed keys (current, then template, then previous) ────────
        var malformedKeys = new List<MalformedKey>(
            current.Malformed.Count + template.Malformed.Count + previous.Malformed.Count);
        foreach (var x in current.Malformed)
            malformedKeys.Add(new MalformedKey(ValidationWorkbook.CurrentResponse,  x.RowNumber, x.XrefId, Map(x.Reason)));
        foreach (var x in template.Malformed)
            malformedKeys.Add(new MalformedKey(ValidationWorkbook.EmptyTemplate,    x.RowNumber, x.XrefId, Map(x.Reason)));
        foreach (var x in previous.Malformed)
            malformedKeys.Add(new MalformedKey(ValidationWorkbook.PreviousResponse, x.RowNumber, x.XrefId, Map(x.Reason)));

        return new AlignmentResult<GdV02Question>(aligned, withinYearRemoved, malformedKeys);
    }

    private static MalformedKeyReason Map(GdMalformedXrefReason r) => r switch
    {
        GdMalformedXrefReason.Blank       => MalformedKeyReason.Blank,
        GdMalformedXrefReason.Duplicate   => MalformedKeyReason.Duplicate,
        GdMalformedXrefReason.Unparseable => MalformedKeyReason.Unparseable,
        _ => throw new ArgumentOutOfRangeException(nameof(r), r, null)
    };
}
