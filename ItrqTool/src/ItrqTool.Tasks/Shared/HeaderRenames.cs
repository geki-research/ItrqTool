namespace ItrqTool.Tasks.Shared;

/// <summary>A section or chapter that has another name in the current year.</summary>
/// <param name="Questions">The matched questions in it.</param>
public sealed record HeaderRename(string OldName, string NewName, int Questions);

/// <summary>
/// Tells a renamed section (or chapter) from questions that moved: it is renamed when the old name is gone,
/// the new name did not exist before, and all its matched questions went from the one to the other. A rename
/// is reported once; the questions in it are not flagged for it (user decision 2026-12-29). A name that only one
/// year has (the other header is blank, or its layout file names no chapters) says nothing about a move, so it
/// is reported once as well.
/// </summary>
public static class HeaderRenames
{
    /// <param name="matched">Old and new name of every matched question.</param>
    /// <param name="oldNames">The names of all previous questions, matched or not.</param>
    /// <param name="newNames">The names of all current questions, matched or not.</param>
    public static IReadOnlyList<HeaderRename> Find(
        IReadOnlyList<(string Old, string New)> matched,
        IEnumerable<string> oldNames, IEnumerable<string> newNames)
    {
        var before = oldNames.Select(DiffText.NormalizeLineBreaks).ToHashSet(StringComparer.Ordinal);
        var after = newNames.Select(DiffText.NormalizeLineBreaks).ToHashSet(StringComparer.Ordinal);
        var pairs = matched
            .GroupBy(p => (Old: DiffText.NormalizeLineBreaks(p.Old), New: DiffText.NormalizeLineBreaks(p.New)))
            .Select(g => (g.Key.Old, g.Key.New, First: g.First(), Count: g.Count()))
            .ToList();

        return pairs
            .Where(p => IsBlank(p.Old) != IsBlank(p.New) || !after.Contains(p.Old) && !before.Contains(p.New)
                        && pairs.Count(o => o.Old == p.Old) == 1
                        && pairs.Count(o => o.New == p.New) == 1)
            .Select(p => new HeaderRename(p.First.Old, p.First.New, p.Count))
            .ToList();
    }

    /// <summary>True when the name changed and that is not explained by a rename.</summary>
    public static bool IsMove(string oldName, string newName, IReadOnlyList<HeaderRename> renames)
        => !DiffText.Same(oldName, newName) && !IsBlank(oldName) && !IsBlank(newName)
           && !renames.Any(r => DiffText.Same(r.OldName, oldName) && DiffText.Same(r.NewName, newName));

    private static bool IsBlank(string name) => string.IsNullOrWhiteSpace(name);
}
