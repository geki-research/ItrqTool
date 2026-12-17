namespace ItrqTool.Tasks.QuestionnaireValidation.Messages;

/// <summary>Fixed messages of the input-cell (required-input) findings.</summary>
public static class InputCellMessages
{
    /// <summary>
    /// <c>input-cell.material-change.missing</c> in GD and RLQ: the 'material change of definition' cell (L) is
    /// blank (PO decision 2026-12-17; previously RLQ "Required input cell L… is empty; …", GD "Missing data.").
    /// </summary>
    public const string MaterialChangeMissing = "Material change of definition: No answer provided.";
}
