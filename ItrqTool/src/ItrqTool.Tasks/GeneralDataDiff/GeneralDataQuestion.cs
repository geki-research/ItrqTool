using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.GeneralDataDiff;

/// <summary>
/// One template-label cell from columns D, E, or F of a General Data question. The Cf* members describe the
/// first conditional format; <paramref name="ConditionalFormats"/> has all of them (null: only the first is known).
/// </summary>
public sealed record GeneralDataAnswerCell(
    int     RowOffset,    // 0-based; row 0 = the question's first row
    string  Column,       // "D" | "E" | "F" (whichever AnswerColumns the config uses)
    string  Text,         // template label, e.g. "<# of Group FTEs>"; "" for a blank cell with a rule
    string? DvType,
    string? DvFormula,
    string? CfOperator,
    string? DvOperator = null,
    string? DvFormula2 = null,
    string? CfType = null,
    string? CfValue = null,
    string? CfValue2 = null,
    IReadOnlyList<ExcelConditionalFormat>? ConditionalFormats = null,
    IReadOnlyList<string>? ListItems = null    // items behind a dropdown reference; null if none or unreadable
)
{
    public CellRules Rules => new(DvType, DvOperator, DvFormula, DvFormula2,
        ConditionalFormats ?? CellRules.FirstFormat(CfType, CfOperator, CfValue, CfValue2), ListItems);
}

/// <summary>
/// One explanation-prompt cell from column G of a General Data question.
/// Separate from GeneralDataAnswerCell because G is treated as a different field type
/// in the diff/rendering layer (prompt text vs answer-template label).
/// </summary>
public sealed record GeneralDataExplanationCell(
    int     RowOffset,
    string  Text,
    string? DvType,
    string? DvFormula,
    string? CfOperator,
    string? DvOperator = null,
    string? DvFormula2 = null,
    string? CfType = null,
    string? CfValue = null,
    string? CfValue2 = null,
    IReadOnlyList<ExcelConditionalFormat>? ConditionalFormats = null,
    IReadOnlyList<string>? ListItems = null
)
{
    public CellRules Rules => new(DvType, DvOperator, DvFormula, DvFormula2,
        ConditionalFormats ?? CellRules.FirstFormat(CfType, CfOperator, CfValue, CfValue2), ListItems);
}

/// <summary>
/// One logical General Data question, potentially spanning multiple sheet rows.
/// </summary>
public sealed record GeneralDataQuestion(
    string  SectionName,
    string  QuestionText,                          // from column C of the question's first row
    string? QuestionNumber,                        // first row's column B; null if empty
    int     RowNumber,                             // first row's sheet row number
    IReadOnlyList<string> RowNumberLabels,         // per-row column B values, length = RowSpan
    IReadOnlyList<GeneralDataAnswerCell> AnswerCells,
    IReadOnlyList<GeneralDataExplanationCell> ExplanationCells,
    // Number and question text of the further rows, and the additional columns that are compared.
    IReadOnlyList<DiffCell>? FurtherCells = null
)
{
    public IReadOnlyList<DiffCell> OtherCells => FurtherCells ?? [];
}
