using System.Text.Json;

namespace ItrqTool.Tasks.Shared;

/// <summary>What the layout files of the three question diffs have in common.</summary>
public interface IDiffLayout
{
    /// <summary>
    /// Further columns to compare: a name of the user's choice → column letter. The two years are paired by
    /// name, so a column may move.
    /// </summary>
    IReadOnlyDictionary<string, string> AdditionalColumns { get; }

    /// <summary>The task's own columns: field name → column letter, <see cref="AdditionalColumns"/> excluded.</summary>
    IReadOnlyList<(string Field, string Column)> OwnColumns { get; }

    /// <summary>What is wrong with this layout beyond the general rules; empty when nothing is.</summary>
    IReadOnlyList<string> Problems => [];

    static readonly IReadOnlyDictionary<string, string> NoColumns = new Dictionary<string, string>();
}

/// <summary>
/// Reads a diff layout file strictly: an unknown field, a column named twice or something that is no column
/// letter stops the task. A field that is silently ignored would leave a column uncompared without a word.
/// </summary>
public static class DiffLayoutFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <returns>The layout; null when the file holds the literal <c>null</c>.</returns>
    /// <exception cref="FormatException">The file has one of the problems above; all of them are named.</exception>
    /// <exception cref="JsonException">The file is no valid JSON.</exception>
    public static T? Parse<T>(string json, string path) where T : class, IDiffLayout
    {
        var problems = new List<string>();
        var given = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var document = JsonDocument.Parse(json))
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                problems.AddRange(FieldProblems<T>(document.RootElement));
                given.UnionWith(document.RootElement.EnumerateObject().Select(p => p.Name));
            }

        if (problems.Count == 0)
        {
            var layout = JsonSerializer.Deserialize<T>(json, Options);
            if (layout is null) return null;
            problems.AddRange(ColumnProblems(layout, given));
            problems.AddRange(layout.Problems);
            if (problems.Count == 0) return layout;
        }

        throw new FormatException($"Layout file '{path}': {string.Join(" ", problems)}");
    }

    /// <summary>All column letters of a layout, upper case.</summary>
    public static IReadOnlyList<string> AllColumns(IDiffLayout layout)
        => layout.OwnColumns.Select(c => c.Column).Concat(layout.AdditionalColumns.Values)
            .Select(c => c.ToUpperInvariant()).Distinct().ToList();

    private static IEnumerable<string> FieldProblems<T>(JsonElement root)
    {
        var known = typeof(T).GetProperties()
            .Where(p => p.CanWrite)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name))
            .ToList();
        var names = root.EnumerateObject().Select(p => p.Name).ToList();

        var unknown = names.Except(known, StringComparer.OrdinalIgnoreCase).ToList();
        if (unknown.Count > 0)
            yield return $"unknown field(s) {Quoted(unknown)}. Known fields: {string.Join(", ", known)}.";

        var repeated = Repeated(names);
        if (repeated.Count > 0)
            yield return $"field(s) {Quoted(repeated)} given more than once.";

        foreach (var additional in root.EnumerateObject().Where(p =>
                     p.Name.Equals(nameof(IDiffLayout.AdditionalColumns), StringComparison.OrdinalIgnoreCase)
                     && p.Value.ValueKind == JsonValueKind.Object))
        {
            var repeatedNames = Repeated(additional.Value.EnumerateObject().Select(p => p.Name.Trim()));
            if (repeatedNames.Count > 0)
                yield return $"additionalColumns gives {Quoted(repeatedNames)} more than once.";
        }
    }

    private static IEnumerable<string> ColumnProblems(IDiffLayout layout, IReadOnlySet<string> given)
    {
        foreach (var name in layout.AdditionalColumns.Keys)
            if (string.IsNullOrWhiteSpace(name))
                yield return "additionalColumns has an entry without a name.";
            else if (DiffCells.OwnRoles.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase))
                yield return $"additionalColumns cannot use the name '{name}', the report uses it for a column of its own.";

        var columns = layout.OwnColumns
            .Concat(layout.AdditionalColumns.Select(c => (Field: $"additionalColumns.{c.Key}", Column: c.Value)))
            .ToList();

        foreach (var (field, column) in columns.Where(c => !IsColumn(c.Column)))
            yield return $"{field} must be a column letter, but is '{column}'.";

        // Two of the task's own columns clash only if the file gives both: a default that nobody wrote must not
        // stop a layout file that has always worked.
        const string additional = "additionalColumns.";
        bool IsGiven(string field) => given.Contains(field) || field.StartsWith(additional, StringComparison.Ordinal);
        foreach (var same in columns.Where(c => c.Column is not null)
                     .GroupBy(c => c.Column, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count(c => IsGiven(c.Field)) > 1
                                 || (g.Count() > 1 && g.Any(c => c.Field.StartsWith(additional, StringComparison.Ordinal)))))
            yield return $"column {same.Key.ToUpperInvariant()} is named more than once: " +
                         $"{string.Join(", ", same.Select(c => c.Field + (IsGiven(c.Field) ? "" : " (default)")))}.";
    }

    private static bool IsColumn(string? letters)
        => letters is not null && A1Address.TryParseCell(letters + "1", out _, out _, out int row, out _) && row == 1;

    private static List<string> Repeated(IEnumerable<string> names)
        => names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();

    private static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"'{n}'"));
}
