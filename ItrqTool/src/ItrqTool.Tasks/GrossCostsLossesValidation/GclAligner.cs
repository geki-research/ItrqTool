using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclAligner — joins GCL rows by key (current ↔ template) ──
//
// Within-year only: both workbooks are read with the same structure file, so every current row has its
// template counterpart with the same key (JoinedByXrefId) — the template row supplies the data
// validation a cell is checked against. There is no cross-year side (user decision 2026-12-18:
// incidents belong to one reference year), so CrossYear is always Neither. No malformed keys: keys
// come from the structure file.
public static class GclAligner
{
    public static AlignmentResult<GclRow> Align(IReadOnlyList<GclRow> current, IReadOnlyList<GclRow> template)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);

        var templateByKey = template.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var currentKeys   = current.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

        var aligned = current.Select(r =>
        {
            var tr = templateByKey.GetValueOrDefault(r.Key);
            return new AlignedQuestion<GclRow>(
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
        return new AlignmentResult<GclRow>(aligned, removed, []);
    }
}
