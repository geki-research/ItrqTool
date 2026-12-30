using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>
/// A GD sheet read for the identity check, with the GD validation parser of its version (questions grouped
/// by question id, answers by answer id).
/// <list type="bullet">
/// <item>A question's wording is its question text (column D). Several question ids often share one text, so
/// its compared text adds the requested types (F) of its answers.</item>
/// <item>An answer's wording is its requested type (F), guidance (E) and requested explanations (I). E is
/// merged over varying spans, so a blank E inherits the last non-blank E of the same display question.</item>
/// <item>Blank and unparseable ids are unusable (the parser skips their rows). A duplicated full id
/// (<c>qid:A-01</c> on two rows) is unusable, and the answers of that question are not compared.</item>
/// </list>
/// </summary>
public sealed class GdIdentitySheet : IIdentitySheet
{
    private static readonly IReadOnlyDictionary<string, FindingEvaluation> NoOverrides =
        new Dictionary<string, FindingEvaluation>();

    private readonly GdStructure _structure;

    private GdIdentitySheet(GdStructure structure) => _structure = structure;

    /// <summary>Loads a GD structure file of any shipped version (the file states it).</summary>
    /// <exception cref="ConfigException">The file is unparseable or invalid.</exception>
    public static GdIdentitySheet Load(string json)
    {
        var (_, version) = StructureRules.Peek(json, [GdStructure.QuestionnaireId]);
        if (version is not ("v01" or "v02"))
            throw new ConfigException($"Configuration is invalid: version must be one of 'v01', 'v02' (found {(version is null ? "nothing" : $"'{version}'")}).");
        return new GdIdentitySheet(GdStructureLoader.Load(json, version));
    }

    public string Label => $"{_structure.Questionnaire} {_structure.Version}";
    public string SheetName => _structure.SheetName!;
    public WorksheetSchemaRef SchemaRef => _structure.SchemaRef;
    public WorksheetStructureSchema Schema => _structure.ToWorksheetSchema();
    public IReadOnlyList<(int First, int Last)> SectionRows =>
        _structure.Sections!.Select(s => (s.FirstDataRow, s.LastDataRow)).ToList();

    public IReadOnlyList<string> AnswerCellColumns
    {
        get
        {
            var c = _structure.Columns!;
            return new[] { c.PreviousAnswer, c.Answer, c.MaterialChange, c.HowExplanation, c.ProvidedBy }
                .Where(s => s?.Column is not null).Select(s => s!.Column!.ToUpperInvariant()).ToList();
        }
    }

    public IdentitySheetContent Read(IReadOnlyList<ExcelRowStructure> rows, ICollection<TaskMessage> messages)
    {
        var c = _structure.Columns!;
        var textColumn = c.Text!.Column!;
        var sections = _structure.Sections!;
        var layout = new QuestionnaireLayout(textColumn, [],
            sections.Select(s => new LayoutSection(s.HeaderRow, s.FirstDataRow, s.LastDataRow, textColumn)).ToList());

        IReadOnlyList<GdMalformedXref> malformed;
        IReadOnlyList<GdSectionHeaderMismatch> headerMismatches;
        IReadOnlyList<Question> questions;
        if (_structure.Version == "v01")
        {
            var r = GdV01QuestionParser.Parse(rows, layout, _structure.ToV01Config(0, NoOverrides), messages);
            (malformed, headerMismatches) = (r.Malformed, r.SectionHeaderMismatches);
            questions = r.Questions.Select(q => new Question(q.XrefId, q.RowNumber, q.QuestionNumber, q.SectionName, q.OriginalText,
                q.Answers.Select(a => new Answer(a.AnswerId, a.AnchorRow, a.Explanations)).ToList())).ToList();
        }
        else
        {
            var r = GdV02QuestionParser.Parse(rows, layout, _structure.ToV02Config(0, [], NoOverrides), messages);
            (malformed, headerMismatches) = (r.Malformed, r.SectionHeaderMismatches);
            questions = r.Questions.Select(q => new Question(q.XrefId, q.RowNumber, q.QuestionNumber, q.SectionName, q.OriginalText,
                q.Answers.Select(a => new Answer(a.AnswerId, a.AnchorRow, a.Explanations)).ToList())).ToList();
        }

        var nameMismatches = headerMismatches
            .Select(m => new StructureNameMismatch(m.HeaderRow, $"{m.NameColumn}{m.HeaderRow}", "section", m.ExpectedName,
                string.IsNullOrWhiteSpace(m.ActualName) ? null : m.ActualName))
            .ToList();

        var byRow = rows.ToDictionary(r => r.RowNumber);
        var guidance = InheritedGuidance(rows, sections, c.QuestionNumber!.Column!, textColumn, c.Guidance!.Column!);
        string Text(int row, string column) =>
            byRow.TryGetValue(row, out var r) && r.CellsByColumn.TryGetValue(column.ToUpperInvariant(), out var cell)
                ? cell.TextValue ?? "" : "";

        var items = new List<IdentityItem>();
        var answers = new Dictionary<string, IReadOnlyList<IdentityItem>>(StringComparer.Ordinal);
        foreach (var q in questions)
        {
            var answerItems = q.Answers.Select(a =>
            {
                var type = Text(a.AnchorRow, c.RequestedType!.Column!).Trim();
                var guide = (guidance.GetValueOrDefault(a.AnchorRow) ?? "").Trim();
                var requested = string.Join(" | ", a.Explanations.Where(x => !string.IsNullOrWhiteSpace(x.Requested)).Select(x => x.Requested!.Trim()));
                var wording = $"Requested type: {Dash(type)}\nGuidance: {Dash(guide)}\nRequested explanations: {Dash(requested)}";
                return new IdentityItem(a.AnswerId ?? NoAnswerId, a.AnchorRow, q.Number, q.Section, wording, wording);
            }).ToList();

            var types = string.Join("\n", q.Answers.Select(a => Text(a.AnchorRow, c.RequestedType!.Column!).Trim()));
            items.Add(new IdentityItem(q.Id, q.Row, q.Number, q.Section, q.Text, q.Text + "\n" + types,
                Detail: "Requested types of the answers: " + string.Join(" | ", q.Answers.Select(a =>
                    $"{a.AnswerId ?? NoAnswerId}: {Dash(Text(a.AnchorRow, c.RequestedType!.Column!).Trim())}"))));
            if (!string.IsNullOrWhiteSpace(q.Id))
                answers[q.Id] = answerItems;
        }

        var unusable = malformed
            .Select(m => new UnusableId(IdentitySide.Current, m.RowNumber, m.XrefId, m.Reason switch
            {
                GdMalformedXrefReason.Blank => UnusableReason.Blank,
                GdMalformedXrefReason.Duplicate => UnusableReason.Duplicate,
                _ => UnusableReason.Unparseable,
            }))
            .ToList();
        var notComparable = malformed
            .Where(m => m.Reason == GdMalformedXrefReason.Duplicate && m.XrefId is not null)
            .Select(m => m.XrefId!.Split(':')[0].Trim())
            .ToHashSet(StringComparer.Ordinal);

        return new IdentitySheetContent(nameMismatches, items, unusable, answers, notComparable)
        {
            MultiRowAnswers = questions
                .SelectMany(q => q.Answers.Where(a => a.Explanations.Count > 1).Select(a => new MultiRowAnswer(
                    a.AnswerId is null ? q.Id ?? $"The question at row {a.AnchorRow}" : $"{q.Id}:{a.AnswerId}",
                    a.Explanations.Select(e => e.RowNumber).Order().ToList())))
                .ToList(),
        };
    }

    /// <summary>The id shown for the single answer of a question written as a bare question id.</summary>
    public const string NoAnswerId = "(single answer)";

    private static string Dash(string s) => s.Length == 0 ? "—" : s;

    // Row → the guidance in effect there: the row's own E, or the last non-blank E above it within the same
    // display question (which starts at a row with a number or text) and section.
    private static Dictionary<int, string?> InheritedGuidance(
        IReadOnlyList<ExcelRowStructure> rows, IReadOnlyList<GdSectionSpec> sections,
        string numberColumn, string textColumn, string guidanceColumn)
    {
        string? Cell(ExcelRowStructure r, string col) =>
            r.CellsByColumn.TryGetValue(col.ToUpperInvariant(), out var cell) && !string.IsNullOrWhiteSpace(cell.TextValue)
                ? cell.TextValue : null;

        var result = new Dictionary<int, string?>();
        foreach (var s in sections)
        {
            string? last = null;
            foreach (var r in rows.Where(r => r.RowNumber >= s.FirstDataRow && r.RowNumber <= s.LastDataRow))
            {
                if (Cell(r, numberColumn) is not null || Cell(r, textColumn) is not null)
                    last = null;   // a new display question starts here
                last = Cell(r, guidanceColumn) ?? last;
                result[r.RowNumber] = last;
            }
        }
        return result;
    }

    private sealed record Answer(string? AnswerId, int AnchorRow, IReadOnlyList<GdExplanationRow> Explanations);

    private sealed record Question(string? Id, int Row, string? Number, string Section, string Text, IReadOnlyList<Answer> Answers);
}
