namespace ItrqTool.Tasks.Shared;

public enum DropdownSourceKind { Inline, Range, Name, Formula }

/// <summary>What a dropdown of a List rule takes its items from, as the diffs see it (<see cref="DvListParser"/>).</summary>
public static class DropdownSource
{
    public static DropdownSourceKind KindOf(string source) => DvListParser.ClassifySource(source) switch
    {
        DvListSourceKind.Inline   => DropdownSourceKind.Inline,
        DvListSourceKind.RangeRef => DropdownSourceKind.Range,
        DvListSourceKind.Formula  => DropdownSourceKind.Formula,
        _                         => DropdownSourceKind.Name
    };
}
