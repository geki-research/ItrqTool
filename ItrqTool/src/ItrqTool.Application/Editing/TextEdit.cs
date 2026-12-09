namespace ItrqTool.Application.Editing;

/// <summary>A replacement in a text: <paramref name="Length"/> characters from <paramref name="Start"/> become <paramref name="Replacement"/>.</summary>
public sealed record TextEdit(int Start, int Length, string Replacement)
{
    /// <summary>Applies the edit to <paramref name="text"/>.</summary>
    public string ApplyTo(string text) => string.Concat(text.AsSpan(0, Start), Replacement, text.AsSpan(Start + Length));
}

/// <summary>What a file opened in the JSON editor is (decides which check runs on it).</summary>
public enum EditorFileRole
{
    /// <summary>A workflow file: checked with the workflow loader rules.</summary>
    Workflow,

    /// <summary>A configuration file: checked for strict JSON syntax and duplicate property names.</summary>
    Config,
}
