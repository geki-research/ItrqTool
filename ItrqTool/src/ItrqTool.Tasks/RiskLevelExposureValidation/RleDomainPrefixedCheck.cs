using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

// ── RleDomainPrefixedCheck — a check whose messages open with the risk domain ──
//
// Wraps another check and puts "{domain}: " in front of each message, so a finding says which risk
// domain it is about ("IT security risk: Missing data (risk level)."). Only the message changes; the
// ids, severities and which findings fire are the wrapped check's. The domain is the finding's question
// text: every per-domain RLE finding carries RleQuestion.QuestionText, the configured domain name.
public sealed class RleDomainPrefixedCheck : IExtensionCheck<RleQuestion>
{
    private readonly IExtensionCheck<RleQuestion> _inner;

    public RleDomainPrefixedCheck(IExtensionCheck<RleQuestion> inner) =>
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    public IReadOnlyList<FindingDescriptor> Descriptors => _inner.Descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<RleQuestion> alignment, FindingEmitter emitter) =>
        _inner.Run(alignment, emitter)
            .Select(f => f with { CheckResult = $"{f.QuestionText}: {f.CheckResult}" })
            .ToList();
}
