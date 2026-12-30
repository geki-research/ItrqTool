using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.IdentityCheck;

/// <summary>
/// One loaded structure file of an identity check: what the header gate checks, which sheet to read, and
/// how that questionnaire version turns the sheet's rows into identified items.
/// </summary>
public interface IIdentitySheet
{
    /// <summary>"clq v01", "rlq-ed v02", … — shown in the report.</summary>
    string Label { get; }
    string SheetName { get; }
    WorksheetSchemaRef SchemaRef { get; }
    WorksheetStructureSchema Schema { get; }

    /// <summary>First and last row of each configured section.</summary>
    IReadOnlyList<(int First, int Last)> SectionRows { get; }

    /// <summary>The columns that hold one input cell per answer (not the explanations); empty: nothing to check.</summary>
    IReadOnlyList<string> AnswerCellColumns => [];

    /// <summary>Reads the sheet's rows (in ascending order) into chapter/section name mismatches and items.</summary>
    IdentitySheetContent Read(IReadOnlyList<ExcelRowStructure> rows, ICollection<TaskMessage> messages);
}

/// <summary>
/// What a sheet reader found. <see cref="Answers"/> holds, per question id, the answers of that question
/// (GD only; empty otherwise). <see cref="AnswersNotComparable"/> lists question ids whose answers cannot be
/// compared (GD: a duplicated full id).
/// </summary>
public sealed record IdentitySheetContent(
    IReadOnlyList<StructureNameMismatch> NameMismatches,
    IReadOnlyList<IdentityItem> Questions,
    IReadOnlyList<UnusableId> Unusable,
    IReadOnlyDictionary<string, IReadOnlyList<IdentityItem>> Answers,
    IReadOnlySet<string> AnswersNotComparable)
{
    /// <summary>The answers that cover several rows (GD, RLQ), see <see cref="UnmergedAnswerCells"/>.</summary>
    public IReadOnlyList<MultiRowAnswer> MultiRowAnswers { get; init; } = [];

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<IdentityItem>> NoAnswers =
        new Dictionary<string, IReadOnlyList<IdentityItem>>();

    public static readonly IReadOnlySet<string> NoIds = new HashSet<string>();
}
