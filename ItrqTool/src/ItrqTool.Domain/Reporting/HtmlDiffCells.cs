namespace ItrqTool.Domain.Reporting;

/// <summary>One compared cell of a question in the diff reports.</summary>
/// <param name="Role">What the column holds, e.g. "Answer" or a name from the layout file.</param>
/// <param name="Address">Cell address in the workbook the question came from, e.g. "D23".</param>
/// <param name="DvDisplay">Readable data-validation rule; "—" if none.</param>
/// <param name="CfDisplay">Readable conditional formats, all of them; "—" if none.</param>
public record HtmlDiffCell(string Role, string Address, string Text, string DvDisplay, string CfDisplay);

/// <summary>
/// A compared cell that differs between the years. Address and text are null for a year in which the cell
/// holds neither text nor a rule.
/// </summary>
public record HtmlDiffCellChange(
    string  Role,
    string? PreviousAddress,
    string? CurrentAddress,
    string? OldText,
    string? NewText,
    string  OldDvDisplay,
    string  NewDvDisplay,
    string  OldCfDisplay,
    string  NewCfDisplay,
    bool    TextChanged,
    bool    DvChanged,
    bool    CfChanged);

/// <summary>A section or chapter with another name in the current year; reported once, not per question.</summary>
/// <param name="Kind">"Section" or "Chapter".</param>
public record HtmlDiffRename(string Kind, string OldName, string NewName, int Questions);
