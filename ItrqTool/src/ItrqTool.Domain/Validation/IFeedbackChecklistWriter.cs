namespace ItrqTool.Domain.Validation;

public interface IFeedbackChecklistWriter
{
    /// <returns>The cells of the template with two data-validation rules; the saved file keeps the enforced one.</returns>
    IReadOnlyList<OverlappingRule> Populate(
        IReadOnlyList<FeedbackChecklistRow>  rows,
        string                               templatePath,
        string                               outputPath,
        FeedbackChecklistWriterOptions       options);
}
