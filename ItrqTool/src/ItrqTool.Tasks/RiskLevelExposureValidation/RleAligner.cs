using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

// ── RleAligner — joins RLE domains by name ──
//
// Within-year: current vs template. Both are read with the CURRENT structure file, so after the domain
// header gate every current domain has its template counterpart (JoinedByXrefId).
// Cross-year: current vs previous by domain name (Ordinal). The previous response is read with its own
// structure file; a domain it does not have is Neither — validation is about the current response and
// uses the previous year only where it has the domain. No malformed keys: names come from the
// structure files, which are validated non-blank and unique.
public static class RleAligner
{
    public static AlignmentResult<RleQuestion> Align(
        IReadOnlyList<RleQuestion> current,
        IReadOnlyList<RleQuestion> template,
        IReadOnlyList<RleQuestion> previous)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(previous);

        var templateByDomain = template.ToDictionary(q => q.Domain, StringComparer.Ordinal);
        var previousByDomain = previous.ToDictionary(q => q.Domain, StringComparer.Ordinal);
        var currentDomains   = current.Select(q => q.Domain).ToHashSet(StringComparer.Ordinal);

        var aligned = current.Select(q =>
        {
            var tq = templateByDomain.GetValueOrDefault(q.Domain);
            var pq = previousByDomain.GetValueOrDefault(q.Domain);
            return new AlignedQuestion<RleQuestion>(
                Current:           q,
                WithinYear:        tq is null ? WithinYearJoin.AddedInResponse : WithinYearJoin.JoinedByXrefId,
                TemplateMatch:     tq,
                RowShifted:        tq is not null && tq.RowNumber != q.RowNumber,
                TextMismatched:    false,
                CrossYear:         pq is null ? CrossYearOutcome.Neither : CrossYearOutcome.Agree,
                PreviousMatch:     pq,
                XrefIdCounterpart: pq,
                MatcherCandidate:  null,
                MatcherBaseScore:  null);
        }).ToList();

        var removed = template.Where(q => !currentDomains.Contains(q.Domain)).ToList();
        return new AlignmentResult<RleQuestion>(aligned, removed, []);
    }
}
