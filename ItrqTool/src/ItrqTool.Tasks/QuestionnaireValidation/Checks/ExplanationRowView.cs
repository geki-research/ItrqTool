namespace ItrqTool.Tasks.QuestionnaireValidation.Checks;

// Requested = the row's requested-explanation cell (I), the trigger of the completeness check;
// RequestedType = the question's (RLQ) or answer's (GD) requested-type cell (F). A finding carries
// both in RequestedData (RequestedDataText.Combine), since the check is about the requested explanation.
public readonly record struct ExplanationRowView(
    string? Requested, string? Current, int RowNumber, string? ProvidedBy, string? RequestedType = null);
