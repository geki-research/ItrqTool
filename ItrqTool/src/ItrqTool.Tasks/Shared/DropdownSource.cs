namespace ItrqTool.Tasks.Shared;

public enum DropdownSourceKind { Inline, Range, Name, Formula }

/// <summary>
/// What a dropdown of a List rule takes its items from, as the diffs see it. The validators classify with
/// <see cref="DvListParser"/>, which takes an inline list with a "$" for a reference and a formula with a comma
/// for an inline list; that is left as it is there.
/// </summary>
public static class DropdownSource
{
    public static DropdownSourceKind KindOf(string source)
    {
        var s = source.Trim();
        if (s.StartsWith('=')) s = s[1..].Trim();

        if (s.Length >= 2 && s.StartsWith('"') && s.EndsWith('"') && !s[1..^1].Replace("\"\"", "").Contains('"'))
            return DropdownSourceKind.Inline;
        if (WithoutQuotedSheetNames(s).Contains('('))
            return DropdownSourceKind.Formula;
        return DvListParser.ClassifySource(s) switch
        {
            DvListSourceKind.Inline => DropdownSourceKind.Inline,
            DvListSourceKind.RangeRef => DropdownSourceKind.Range,
            _ => DropdownSourceKind.Name
        };
    }

    // 'Lists (2)'!$A$1:$A$3 → !$A$1:$A$3
    private static string WithoutQuotedSheetNames(string s)
        => string.Concat(s.Split('\'').Where((_, i) => i % 2 == 0));
}
