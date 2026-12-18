using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclIncidentNumberFrozenCheck — the pre-filled incident number was changed ──
//
// frozen-value.incident-number.changed (FrozenValue, Error; user decision 2026-12-18): the template numbers
// the table rows (B10 = 1 … B1090 = 1081). Every table row — used or not — whose number differs from
// the template's (trimmed text, Ordinal; an emptied cell counts) is reported.
public sealed class GclIncidentNumberFrozenCheck : IExtensionCheck<GclRow>
{
    public const string ChangedId = "frozen-value.incident-number.changed";

    private readonly string _column;
    private readonly IReadOnlyList<FindingDescriptor> _descriptors;

    public GclIncidentNumberFrozenCheck(string column)
    {
        if (string.IsNullOrWhiteSpace(column)) throw new ArgumentException("column must be non-empty.", nameof(column));
        _column = column;
        _descriptors =
        [
            new FindingDescriptor(ChangedId, FindingEvaluation.Error, ValidationCheck.FrozenValue,
                "The pre-filled incident number differs from the empty template."),
        ];
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var findings = new List<ValidationFinding>();
        foreach (var aq in alignment.Aligned)
        {
            if (aq.WithinYear != WithinYearJoin.JoinedByXrefId || aq.Current.Kind != GclRowKind.Incident)
                continue;

            var actual = aq.Current.Number?.Trim();
            var expected = aq.TemplateMatch!.Number?.Trim();
            if (string.Equals(actual, expected, StringComparison.Ordinal))
                continue;

            var address = $"{_column}{aq.Current.RowNumber}";
            findings.Add(emitter.Emit(ChangedId,
                address, expected, aq.Current.QuestionText,
                requestedData: emitter.RequestedDataNotApplicable, providedBy: null,
                $"Incident number at {address} differs from the template. Expected (template): {Show(expected)}. " +
                $"Actual (response): {Show(actual)}."));
        }
        return findings;
    }

    private static string Show(string? text) => string.IsNullOrEmpty(text) ? "(empty)" : text;
}
