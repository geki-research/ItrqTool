using System.Text.RegularExpressions;
using ItrqTool.Tasks.Shared;

namespace ItrqTool.Tasks.ControlLevelQuestionDiff;

public sealed record AuditQuestion(
    string  ChapterName,
    string  SectionName,
    string  QuestionText,      // prefix stripped
    string  OriginalText,      // raw cell text
    string? QuestionNumber,    // e.g. "1.2", null if no prefix
    int     RowNumber,
    // The answer cell and the additional columns that are compared; blank cells without a rule are left out.
    IReadOnlyList<DiffCell> Cells
)
{
    private static readonly Regex PrefixPattern =
        new(@"^\d+\.\d+\)?\s*", RegexOptions.Compiled);

    private static readonly Regex NumberPattern =
        new(@"^(\s*)\d+\.\d+", RegexOptions.Compiled);

    /// <summary>
    /// The cell text without its number, everything else as written: ")" and spacing around the number count.
    /// </summary>
    public string TextAroundNumber => NumberPattern.Replace(OriginalText, "$1", 1);

    public static string StripPrefix(string text)
    {
        text = text.Trim();
        var m = PrefixPattern.Match(text);
        return m.Success ? text[m.Length..].Trim() : text;
    }

    // Returns "1.2" from "1.2) Some text", or null if no prefix.
    public static string? ExtractNumber(string text)
    {
        text = text.Trim();
        var m = PrefixPattern.Match(text);
        if (!m.Success) return null;
        // match is e.g. "1.2) " — strip the closing ")" and whitespace
        return m.Value.TrimEnd().TrimEnd(')').Trim();
    }
}
