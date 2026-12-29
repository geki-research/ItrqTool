using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>
/// A CLQ sheet read for the identity check, with the shared question parser over the structure file's
/// layout (as CLQ validation reads it). The id is the xref cell as written; the wording is the question text
/// without its "1.2)" number prefix; the section shows "chapter / section".
/// </summary>
public sealed class ClqIdentitySheet(ClqStructure structure) : IIdentitySheet
{
    public string Label => $"{structure.Questionnaire} {structure.Version}";
    public string SheetName => structure.SheetName!;
    public WorksheetSchemaRef SchemaRef => structure.SchemaRef;
    public WorksheetStructureSchema Schema => structure.ToWorksheetSchema();
    public IReadOnlyList<(int First, int Last)> SectionRows =>
        structure.ToLayout().Sections.Select(s => (s.FirstQuestionRow, s.LastQuestionRow)).ToList();

    public IdentitySheetContent Read(IReadOnlyList<ExcelRowStructure> rows, ICollection<TaskMessage> messages)
    {
        var textColumn = structure.Columns!.Text!.Column!;
        var mismatches = StructureNameCheck.Verify(rows, textColumn, structure.NameExpectations());

        var xrefColumn = structure.Columns.XrefId!.Column!.ToUpperInvariant();
        var parsed = QuestionParser.Parse(rows, structure.ToLayout(), ctx =>
        {
            var original = Cell(ctx.Row, textColumn) ?? "";
            return new Row(ctx.RowNumber, Cell(ctx.Row, xrefColumn),
                QuestionNumberParser.ExtractNumber(original), QuestionNumberParser.StripPrefix(original), original,
                string.IsNullOrEmpty(ctx.ChapterName) ? ctx.SectionName : $"{ctx.ChapterName} / {ctx.SectionName}");
        }, messages);

        var items = parsed
            .Select(q => new IdentityItem(q.XrefId, q.RowNumber, q.QuestionNumber, q.SectionName, q.QuestionText, q.QuestionText))
            .ToList();
        return new IdentitySheetContent(mismatches, items, [], IdentitySheetContent.NoAnswers, IdentitySheetContent.NoIds);
    }

    private static string? Cell(ExcelRowStructure row, string column) =>
        row.CellsByColumn.TryGetValue(column.ToUpperInvariant(), out var cell) ? cell.TextValue : null;

    // The shared parser needs a record with the alignment identity fields.
    private sealed record Row(
        int RowNumber, string? XrefId, string? QuestionNumber, string QuestionText, string OriginalText, string SectionName)
        : IAlignmentIdentity;
}
