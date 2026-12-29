using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;

namespace ItrqTool.Tasks.ControlLevelQuestionValidationV02;

/// <summary>
/// Runs a check with every question whose text was emptied in the response named by the template's number and text,
/// as <c>ClqBaselineChecks</c> does for its own findings (user decision 2026-12-28).
/// </summary>
internal sealed class ClqV02NamedByTemplate(IExtensionCheck<ClqV02Question> check) : IExtensionCheck<ClqV02Question>
{
    public IReadOnlyList<FindingDescriptor> Descriptors => check.Descriptors;

    public IReadOnlyList<ValidationFinding> Run(AlignmentResult<ClqV02Question> alignment, FindingEmitter emitter) =>
        check.Run(alignment with { Aligned = alignment.Aligned.Select(Named).ToList() }, emitter);

    private static AlignedQuestion<ClqV02Question> Named(AlignedQuestion<ClqV02Question> aq) =>
        aq.TemplateMatch is { } template && string.IsNullOrWhiteSpace(aq.Current.QuestionText)
            ? aq with { Current = aq.Current with { QuestionNumber = template.QuestionNumber, QuestionText = template.QuestionText } }
            : aq;
}
