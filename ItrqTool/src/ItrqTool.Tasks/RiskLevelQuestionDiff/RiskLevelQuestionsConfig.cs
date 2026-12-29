using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.RiskLevelQuestionDiff;

public sealed record SectionDefinition(int SectionRow, int FirstQuestionRow, int LastQuestionRow);

public sealed class RiskLevelQuestionsConfig : IDiffLayout
{
    private readonly string? _answerColumn;

    public string SheetName { get; init; } = "Risk Level Questions";
    public string NumberColumn { get; init; } = "B";
    public string TextColumn { get; init; } = "C";
    public string AnswerColumn { get => _answerColumn ?? InputColumn ?? "D"; init => _answerColumn = value; }
    /// <summary>Other name of <see cref="AnswerColumn"/>, the one the CLQ layout file uses.</summary>
    public string? InputColumn { get; init; }
    public string ExplanationColumn { get; init; } = "E";
    // Each entry: "<sectionRow>:<firstQuestionRow>-<lastQuestionRow>"
    public IReadOnlyList<string> SectionRows { get; init; } = [];

    /// <inheritdoc cref="IDiffLayout.AdditionalColumns"/>
    public IReadOnlyDictionary<string, string> AdditionalColumns { get; init => field = value ?? IDiffLayout.NoColumns; } = IDiffLayout.NoColumns;

    public IReadOnlyList<(string Field, string Column)> OwnColumns =>
        [("numberColumn", NumberColumn), ("textColumn", TextColumn), (InputColumn is null ? "answerColumn" : "inputColumn", AnswerColumn),
         ("explanationColumn", ExplanationColumn)];

    public IReadOnlyList<string> Problems =>
        InputColumn is not null && _answerColumn is not null
            ? ["answerColumn and inputColumn name the same column; give only one of them."]
            : [];

    public IReadOnlyList<SectionDefinition> ParsedSections =>
        SectionRows.Select(ParseEntry).ToList();

    private static SectionDefinition ParseEntry(string entry)
    {
        var colonIdx = entry.IndexOf(':');
        if (colonIdx < 1)
            throw new FormatException(
                $"Section entry '{entry}' must be in format '<sectionRow>:<first>-<last>'.");

        var dashIdx = entry.IndexOf('-', colonIdx + 1);
        if (dashIdx < 0)
            throw new FormatException(
                $"Section entry '{entry}' must be in format '<sectionRow>:<first>-<last>'.");

        if (!int.TryParse(entry[..colonIdx], out int sectionRow) || sectionRow <= 0)
            throw new FormatException(
                $"Section entry '{entry}': sectionRow must be a positive integer.");

        if (!int.TryParse(entry[(colonIdx + 1)..dashIdx], out int first) || first <= 0)
            throw new FormatException(
                $"Section entry '{entry}': firstQuestionRow must be a positive integer.");

        if (!int.TryParse(entry[(dashIdx + 1)..], out int last) || last <= 0)
            throw new FormatException(
                $"Section entry '{entry}': lastQuestionRow must be a positive integer.");

        if (first <= sectionRow)
            throw new FormatException(
                $"Section entry '{entry}': firstQuestionRow ({first}) must be greater than sectionRow ({sectionRow}).");

        if (last < first)
            throw new FormatException(
                $"Section entry '{entry}': lastQuestionRow ({last}) must not be less than firstQuestionRow ({first}).");

        return new SectionDefinition(sectionRow, first, last);
    }
}
