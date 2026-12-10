using ItrqTool.Tasks.QuestionnaireValidation.Alignment;

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

/// <summary>
/// One RLE domain as read from a workbook. <see cref="RowNumber"/> is the ANSWER row (the row below the
/// domain name), so every finding the core checks emit addresses the answer cells (G/H). The domain
/// name is the identity: it is the <see cref="XrefId"/> (alignment key within and across years) and the
/// question text shown in findings. The name is the CONFIGURED one; the domain-header gate has already
/// verified that the workbook shows it.
/// </summary>
public sealed record RleQuestion : IAlignmentIdentity
{
    public required int RowNumber { get; init; }
    public required string Domain { get; init; }

    /// <summary>E — last year's answer as carried into this workbook.</summary>
    public string? PreviousAnswer { get; init; }
    /// <summary>F — last year's explanation as carried into this workbook.</summary>
    public string? PreviousExplanation { get; init; }
    /// <summary>G — the self-assessed risk level.</summary>
    public string? Answer { get; init; }
    /// <summary>G's native value (a double for a number), for DV conformance.</summary>
    public object? AnswerNativeValue { get; init; }
    /// <summary>H — the explanation of the risk level.</summary>
    public string? Explanation { get; init; }
    /// <summary>K — who (is to) provide(s) the answer.</summary>
    public string? ProvidedBy { get; init; }

    // G's data-validation rule.
    public string? AnswerDvType { get; init; }
    public string? AnswerDvOperator { get; init; }
    public string? AnswerDvFormula { get; init; }
    public string? AnswerDvFormula2 { get; init; }
    /// <summary>G's allowed values (inline list parsed, range-ref / named list resolved); null when unresolved.</summary>
    public IReadOnlyList<string>? AnswerDvListValues { get; init; }

    // ── IAlignmentIdentity ──
    public string? XrefId => Domain;
    public string OriginalText => Domain;
    public string QuestionText => Domain;
    public string SectionName => "";
    public string? QuestionNumber => null;
}
