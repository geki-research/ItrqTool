namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

/// <summary>
/// The auditor's cells of one worksheet row besides question text and requested explanation, as read: nothing is
/// carried down from the row above, so an emptied cell shows as empty.
/// </summary>
public sealed record AuditorCells(string? QuestionNumber, string? Guidance, string? RequestedType);

/// <summary>
/// One worksheet row of a question for the comparison of the auditor's texts with the empty template
/// (<see cref="QuestionTextAlteredCell{T}"/>).
/// </summary>
/// <param name="Key">Identifies the row within its question: GD the full XrefId, RLQ the position.</param>
/// <param name="AnswerKey">
/// The answer the row belongs to. The rows of an answer only one workbook has are not compared (GD reports the
/// answer itself). RLQ: always empty.
/// </param>
/// <param name="Texts">The row's texts, in the order of the check's columns.</param>
public sealed record AuditorRowView(
    string Key, string AnswerKey, int RowNumber, string? ProvidedBy, string? RequestedType, IReadOnlyList<string?> Texts);

/// <summary>A column of auditor texts and its name in the finding.</summary>
public sealed record AuditorColumn(string Column, string Name)
{
    /// <summary>The columns whose texts <see cref="Texts"/> lists, in the same order.</summary>
    public static IReadOnlyList<AuditorColumn> All(
        string questionNumber, string guidance, string requestedType, string requestedExplanation) =>
    [
        new(questionNumber, "question number"), new(guidance, "guidance"),
        new(requestedType, "requested format"), new(requestedExplanation, "requested explanation"),
    ];

    public static IReadOnlyList<string?> Texts(AuditorCells? cells, string? requestedExplanation) =>
        [cells?.QuestionNumber, cells?.Guidance, cells?.RequestedType, requestedExplanation];
}
