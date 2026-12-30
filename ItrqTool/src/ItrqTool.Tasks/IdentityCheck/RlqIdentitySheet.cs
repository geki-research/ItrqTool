using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.RiskLevelQuestionValidationV01;
using ItrqTool.Tasks.RiskLevelQuestionValidationV02;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>
/// An RLQ (or RLQ-ED) sheet read for the identity check, with the RLQ validation parser of its version, so a
/// question groups its rows exactly as validation groups them (a contiguous run of one id). The id is that
/// group's id; the wording is the question text of its first row.
/// </summary>
public sealed class RlqIdentitySheet(RlqStructure structure) : IIdentitySheet
{
    private static readonly IReadOnlyDictionary<string, FindingEvaluation> NoOverrides =
        new Dictionary<string, FindingEvaluation>();

    public string Label => $"{structure.Questionnaire} {structure.Version}";
    public string SheetName => structure.SheetName!;
    public WorksheetSchemaRef SchemaRef => structure.SchemaRef;
    public WorksheetStructureSchema Schema => structure.ToWorksheetSchema();
    public IReadOnlyList<(int First, int Last)> SectionRows =>
        structure.ToLayout().Sections.Select(s => (s.FirstQuestionRow, s.LastQuestionRow)).ToList();

    public IReadOnlyList<string> AnswerCellColumns
    {
        get
        {
            var c = structure.Columns!;
            return new[]
                {
                    c.PreviousAnswer, c.PreviousAnswerHolding, c.PreviousAnswerEboe, c.Answer, c.AnswerHolding, c.AnswerEboe,
                    c.MaterialChange, c.HowExplanation, c.ProvidedBy,
                }
                .Where(s => s?.Column is not null).Select(s => s!.Column!.ToUpperInvariant()).ToList();
        }
    }

    public IdentitySheetContent Read(IReadOnlyList<ExcelRowStructure> rows, ICollection<TaskMessage> messages)
    {
        var mismatches = StructureNameCheck.Verify(rows, structure.Columns!.Text!.Column!, structure.NameExpectations());
        var layout = structure.ToLayout();

        // An id that comes back further down is another question to the parser, so rows are only collected per group.
        var multiRow = new List<MultiRowAnswer>();
        void Note(string? id, IReadOnlyList<RlqExplanationRow> group)
        {
            if (group.Count > 1)
                multiRow.Add(new MultiRowAnswer(id ?? $"The question at row {group[0].RowNumber}", group.Select(r => r.RowNumber).ToList()));
        }

        var items = structure.Version == "v01"
            ? RlqV01QuestionParser.Parse(rows, layout, structure.ToV01Config(0, NoOverrides), messages)
                .Select(q =>
                {
                    Note(q.XrefId, q.ExplanationRows);
                    return Item(q.XrefId, q.RowNumber, q.QuestionNumber, q.SectionName, q.OriginalText);
                }).ToList()
            : RlqV02QuestionParser.Parse(rows, layout, structure.ToV02Config(0, [], NoOverrides), messages)
                .Select(q =>
                {
                    Note(q.XrefId, q.ExplanationRows);
                    return Item(q.XrefId, q.RowNumber, q.QuestionNumber, q.SectionName, q.OriginalText);
                }).ToList();

        return new IdentitySheetContent(mismatches, items, [], IdentitySheetContent.NoAnswers, IdentitySheetContent.NoIds)
        {
            MultiRowAnswers = multiRow,
        };
    }

    private static IdentityItem Item(string? id, int row, string? number, string section, string text) =>
        new(id, row, number, section, text, text);
}
