using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclScoped — runs a check on some GCL rows only ──
//
// The core primitives (DvConformanceCell, FrozenConstraintCell) iterate every aligned row. A GCL sheet
// mixes row kinds (fields, totals, incident rows), and one column letter means different things on
// different rows (C is the reference year on row 3 and a submission date on row 10), so each check is
// wrapped: it sees only the rows <c>applies</c> accepts, and — when <c>questionText</c> is given — those
// rows carry that text as their QuestionText (the table header of the column the check looks at).
public sealed class GclScoped : IExtensionCheck<GclRow>
{
    private readonly IExtensionCheck<GclRow> _inner;
    private readonly Func<GclRow, bool> _applies;
    private readonly string? _questionText;

    public GclScoped(IExtensionCheck<GclRow> inner, Func<GclRow, bool> applies, string? questionText = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _applies = applies ?? throw new ArgumentNullException(nameof(applies));
        _questionText = questionText;
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _inner.Descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<GclRow> alignment, FindingEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(alignment);
        ArgumentNullException.ThrowIfNull(emitter);

        var scoped = alignment.Aligned
            .Where(a => _applies(a.Current))
            .Select(a => _questionText is null
                ? a
                : a with
                {
                    Current = a.Current with { Text = _questionText },
                    TemplateMatch = a.TemplateMatch is null ? null : a.TemplateMatch with { Text = _questionText },
                })
            .ToList();
        return _inner.Run(new AlignmentResult<GclRow>(scoped, alignment.WithinYearRemoved, alignment.MalformedKeys), emitter);
    }
}
