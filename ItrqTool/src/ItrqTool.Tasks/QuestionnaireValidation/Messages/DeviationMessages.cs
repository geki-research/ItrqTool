namespace ItrqTool.Tasks.QuestionnaireValidation.Messages;

/// <summary>
/// The <c>cross-year.answer-deviation</c> message of the relative-deviation checks (RLQ
/// <c>CrossYearDeviationCell</c>, GD <c>GdAnswerDeviationCell</c> / <c>GdV02AnswerDeviationCell</c>;
/// PO decision 2026-12-17). The CLQ baseline finding of the same id (also Information by default) measures an
/// absolute difference and keeps its own message.
/// </summary>
public static class DeviationMessages
{
    /// <summary>
    /// "The value in cell H4 (100) indicates a significant relative change compared to the previous value
    /// (5)." followed, when the question has a material-change cell (<paramref name="hasMaterialChangeQuestion"/>),
    /// by "The question 'material change of definition' is answered with 'Yes'." — or "… is not answered."
    /// when that cell is blank. Values are shown trimmed.
    /// </summary>
    public static string SignificantRelativeChange(
        string cell, string current, string previous, bool hasMaterialChangeQuestion, string? materialChange)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cell);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(previous);

        var text = $"The value in cell {cell} ({current.Trim()}) indicates a significant relative change " +
                   $"compared to the previous value ({previous.Trim()}).";
        if (!hasMaterialChangeQuestion)
            return text;

        return string.IsNullOrWhiteSpace(materialChange)
            ? text + " The question 'material change of definition' is not answered."
            : text + $" The question 'material change of definition' is answered with '{materialChange.Trim()}'.";
    }
}
