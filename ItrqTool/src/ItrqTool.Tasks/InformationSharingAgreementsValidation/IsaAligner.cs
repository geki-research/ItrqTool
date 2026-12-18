using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

// ── IsaAligner — joins ISA rows by key (current ↔ template) ──
//
// Within-year: both workbooks are read with the current structure file, so every current row has its
// template counterpart with the same key (JoinedByXrefId) — the template row supplies the data
// validation a cell is checked against. CrossYear is always Neither: the one cross-year rule (an
// agreement still active last year is listed again) compares by agreement NAME across the whole table,
// not row by row, and runs after the pipeline (IsaAgreementNotListedCheck). No malformed keys: keys
// come from the structure file.
public static class IsaAligner
{
    public static AlignmentResult<IsaRow> Align(IReadOnlyList<IsaRow> current, IReadOnlyList<IsaRow> template)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);

        var templateByKey = template.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var currentKeys   = current.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

        var aligned = current.Select(r =>
        {
            var tr = templateByKey.GetValueOrDefault(r.Key);
            return new AlignedQuestion<IsaRow>(
                Current:           r,
                WithinYear:        tr is null ? WithinYearJoin.AddedInResponse : WithinYearJoin.JoinedByXrefId,
                TemplateMatch:     tr,
                RowShifted:        tr is not null && tr.RowNumber != r.RowNumber,
                TextMismatched:    false,
                CrossYear:         CrossYearOutcome.Neither,
                PreviousMatch:     null,
                XrefIdCounterpart: null,
                MatcherCandidate:  null,
                MatcherBaseScore:  null);
        }).ToList();

        var removed = template.Where(r => !currentKeys.Contains(r.Key)).ToList();
        return new AlignmentResult<IsaRow>(aligned, removed, []);
    }
}
