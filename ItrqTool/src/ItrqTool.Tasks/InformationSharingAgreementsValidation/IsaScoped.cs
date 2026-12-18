using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

// ── IsaScoped — runs a check on some ISA rows only ──
//
// The core primitives (DvConformanceCell, FrozenConstraintCell) iterate every aligned row. ISA checks
// differ in which rows they see (the DV of every table row, the input of USED rows only), and each
// finding names the table header of the column it looks at, so each check is wrapped: it sees only the
// rows <c>applies</c> accepts, and — when <c>questionText</c> is given — those rows carry that text as
// their QuestionText. Copied from GclScoped (duplicate-and-defer).
public sealed class IsaScoped : IExtensionCheck<IsaRow>
{
    private readonly IExtensionCheck<IsaRow> _inner;
    private readonly Func<IsaRow, bool> _applies;
    private readonly string? _questionText;

    public IsaScoped(IExtensionCheck<IsaRow> inner, Func<IsaRow, bool> applies, string? questionText = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _applies = applies ?? throw new ArgumentNullException(nameof(applies));
        _questionText = questionText;
    }

    public IReadOnlyList<FindingDescriptor> Descriptors => _inner.Descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<IsaRow> alignment, FindingEmitter emitter)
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
        return _inner.Run(new AlignmentResult<IsaRow>(scoped, alignment.WithinYearRemoved, alignment.MalformedKeys), emitter);
    }
}
