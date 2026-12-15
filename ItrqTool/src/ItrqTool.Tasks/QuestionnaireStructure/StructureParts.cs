using System.Text.Json;
using System.Text.RegularExpressions;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.QuestionnaireStructure;

// ── The parts the CLQ and RLQ structure files share ──
//
// A structure file states every fact of one worksheet version once: sheet name, header row, each role's
// column letter with the header text expected above it, and the declared chapters / sections with their
// expected names. It holds STRUCTURE ONLY; task settings are node parameters. The format follows the GD
// structure files (GeneralData/GdStructure); GdStructure and RleStructure keep their own copies.

/// <summary>
/// One role's column: its letter, the header text expected in that column ("" for a blank header cell),
/// and optionally the row that header sits on when it is not the file's <c>headerRow</c> (CLQ's
/// strengths / weaknesses headers sit one row lower). <see cref="AcceptedVariants"/> lists further header
/// texts that also match.
/// </summary>
public sealed class StructureColumnSpec
{
    public string? Column { get; init; }
    public string? Header { get; init; }
    public int? Row { get; init; }
    public IReadOnlyList<string>? AcceptedVariants { get; init; }
}

/// <summary>A chapter header row and the chapter name expected in the text column there.</summary>
public sealed class StructureChapterSpec
{
    public int? Row { get; init; }
    public string? ExpectedName { get; init; }
}

/// <summary>
/// A section: its header row (section name in the text column), the question rows it spans
/// (inclusive), and the expected section name.
/// </summary>
public sealed class StructureSectionSpec
{
    public int? HeaderRow { get; init; }
    public int? FirstDataRow { get; init; }
    public int? LastDataRow { get; init; }
    public string? ExpectedName { get; init; }
}

/// <summary>
/// A role as a structure file type declares it: its JSON name, its declaration (null when absent), and
/// whether the file's questionnaire and version require it. A role that is not part of that version
/// must be absent.
/// </summary>
public readonly record struct StructureRole(string Name, StructureColumnSpec? Spec, bool PartOfVersion);

/// <summary>The validation rules and mappings both structure file types apply.</summary>
public static class StructureRules
{
    public const int SupportedFormatVersion = 1;

    private static readonly Regex ColumnLetterPattern = new(@"^[A-Za-z]+$", RegexOptions.Compiled);

    /// <summary>Rules for questionnaire, version, formatVersion, sheetName and headerRow.</summary>
    public static void ValidateHeaderFields(
        string? questionnaire, IReadOnlyCollection<string> questionnaires,
        string? version, IReadOnlyCollection<string> versions, string? expectedVersion,
        int? formatVersion, string? sheetName, int? headerRow, List<string> errors)
    {
        if (questionnaire is null || !questionnaires.Contains(questionnaire))
            errors.Add($"questionnaire must be {OneOf(questionnaires)} (found {Show(questionnaire)}).");

        if (expectedVersion is not null)
        {
            if (!string.Equals(version, expectedVersion, StringComparison.Ordinal))
                errors.Add($"version must be '{expectedVersion}' (found {Show(version)}).");
        }
        else if (version is null || !versions.Contains(version))
        {
            errors.Add($"version must be {OneOf(versions)} (found {Show(version)}).");
        }

        if (formatVersion is null)
            errors.Add("formatVersion is required.");
        else if (formatVersion != SupportedFormatVersion)
            errors.Add($"formatVersion {formatVersion} is not supported (expected {SupportedFormatVersion}).");
        if (string.IsNullOrWhiteSpace(sheetName))
            errors.Add("sheetName is required.");
        if (headerRow is null)
            errors.Add("headerRow is required.");
        else if (headerRow <= 0)
            errors.Add($"headerRow ({headerRow}) must be a positive integer.");
    }

    /// <summary>Rules for the role declarations: required / not allowed, letters, headers, distinct letters.</summary>
    public static void ValidateColumns(IReadOnlyList<StructureRole>? roles, string partName, List<string> errors)
    {
        if (roles is null)
        {
            errors.Add("columns is required.");
            return;
        }

        var lettersOk = true;
        foreach (var (role, spec, partOfVersion) in roles)
        {
            if (!partOfVersion)
            {
                if (spec is not null)
                {
                    errors.Add($"columns.{role} is not part of {partName}.");
                    lettersOk = false;
                }
                continue;
            }
            if (spec is null)
            {
                errors.Add($"columns.{role} is required.");
                lettersOk = false;
                continue;
            }
            if (string.IsNullOrWhiteSpace(spec.Column))
            {
                errors.Add($"columns.{role}.column must not be empty.");
                lettersOk = false;
            }
            else if (!ColumnLetterPattern.IsMatch(spec.Column))
            {
                errors.Add($"columns.{role}.column must be a valid column letter (e.g. 'A', 'AA').");
                lettersOk = false;
            }
            if (spec.Header is null)
                errors.Add($"columns.{role}.header is required (use \"\" for a blank header cell).");
            if (spec.Row is <= 0)
                errors.Add($"columns.{role}.row ({spec.Row}) must be a positive integer.");
            if (spec.AcceptedVariants is not null && spec.AcceptedVariants.Any(v => v is null))
                errors.Add($"columns.{role}.acceptedVariants must not contain null.");
        }

        if (lettersOk)
        {
            var letters = roles.Where(r => r.Spec is not null)
                .Select(r => r.Spec!.Column!.ToUpperInvariant()).ToList();
            if (letters.Distinct().Count() != letters.Count)
                errors.Add("Column letters must be distinct.");
        }
    }

    /// <summary>
    /// Rules for chapters (null when the questionnaire has none) and sections: rows positive and below the
    /// header row, a section's rows after its header, names non-blank and trimmed, and no row used twice.
    /// </summary>
    public static void ValidateBlocks(
        IReadOnlyList<StructureChapterSpec?>? chapters, bool chaptersAllowed,
        IReadOnlyList<StructureSectionSpec?>? sections, int? headerRow, List<string> errors)
    {
        var used = new Dictionary<int, string>();
        void Claim(int row, string by)
        {
            if (used.TryGetValue(row, out var other))
                errors.Add($"{by} uses row {row}, which {other} uses already.");
            else
                used[row] = by;
        }

        if (!chaptersAllowed && chapters is not null)
            errors.Add("chapters is not part of this questionnaire.");
        else if (chaptersAllowed && chapters is null)
            errors.Add("chapters is required (use [] when there are none).");
        else if (chapters is not null)
        {
            for (var i = 0; i < chapters.Count; i++)
            {
                var at = $"chapters[{i}]";
                var c = chapters[i];
                if (c is null) { errors.Add($"{at} must not be null."); continue; }
                ValidateName(c.ExpectedName, at, errors);
                if (RowOk(c.Row, $"{at}.row", headerRow, errors))
                    Claim(c.Row!.Value, at);
            }
        }

        if (sections is null)
        {
            errors.Add("sections is required.");
            return;
        }
        if (sections.Count == 0)
        {
            errors.Add("sections must list at least one section.");
            return;
        }

        for (var i = 0; i < sections.Count; i++)
        {
            var at = $"sections[{i}]";
            var s = sections[i];
            if (s is null) { errors.Add($"{at} must not be null."); continue; }
            ValidateName(s.ExpectedName, at, errors);

            var headerOk = RowOk(s.HeaderRow, $"{at}.headerRow", headerRow, errors);
            var firstOk = RowOk(s.FirstDataRow, $"{at}.firstDataRow", headerRow, errors);
            var lastOk = RowOk(s.LastDataRow, $"{at}.lastDataRow", headerRow, errors);
            if (!(headerOk && firstOk && lastOk))
                continue;

            if (s.FirstDataRow <= s.HeaderRow)
            {
                errors.Add($"{at}.firstDataRow ({s.FirstDataRow}) must be greater than headerRow ({s.HeaderRow}).");
                continue;
            }
            if (s.LastDataRow < s.FirstDataRow)
            {
                errors.Add($"{at}.lastDataRow ({s.LastDataRow}) must not be less than firstDataRow ({s.FirstDataRow}).");
                continue;
            }

            Claim(s.HeaderRow!.Value, $"{at} (header)");
            for (var row = s.FirstDataRow!.Value; row <= s.LastDataRow!.Value; row++)
                Claim(row, at);
        }
    }

    /// <summary>The header check as the worksheet-structure gate consumes it, ordered by column index.</summary>
    public static WorksheetStructureSchema ToWorksheetSchema(
        string questionnaire, string version, string sheetName, int headerRow, IEnumerable<StructureRole> roles) =>
        new(
            SchemaFormatVersion: SupportedFormatVersion,
            Questionnaire: questionnaire,
            QuestionnaireVersion: version,
            SheetName: sheetName,
            HeaderRow: headerRow,
            Columns: roles
                .Where(r => r.Spec is not null)
                .Select(r => r.Spec!)
                .OrderBy(s => s.Column!.Length)
                .ThenBy(s => s.Column!.ToUpperInvariant(), StringComparer.Ordinal)
                .Select(s => new WorksheetSchemaColumn(
                    Column: s.Column!.ToUpperInvariant(),
                    Row: s.Row,
                    CanonicalHeader: s.Header!,
                    AcceptedVariants: s.AcceptedVariants))
                .ToList());

    /// <summary>
    /// Reads the top-level "questionnaire" and "version" of a structure file before strict loading, so a file
    /// of another questionnaire is reported as such and not by its first unknown role. Unparseable JSON is
    /// left to the strict loader.
    /// </summary>
    /// <exception cref="ConfigException">The file names another questionnaire.</exception>
    public static (string? Questionnaire, string? Version) Peek(string json, IReadOnlyCollection<string>? questionnaires = null)
    {
        string? questionnaire = null, version = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (p.Value.ValueKind != JsonValueKind.String) continue;
                    if (string.Equals(p.Name, "questionnaire", StringComparison.OrdinalIgnoreCase)) questionnaire = p.Value.GetString();
                    if (string.Equals(p.Name, "version", StringComparison.OrdinalIgnoreCase)) version = p.Value.GetString();
                }
        }
        catch (JsonException)
        {
            return (null, null);
        }
        if (questionnaires is not null && questionnaire is not null && !questionnaires.Contains(questionnaire))
            throw new ConfigException(
                $"Configuration is invalid: questionnaire must be {OneOf(questionnaires)} (found '{questionnaire}').");
        return (questionnaire, version);
    }

    private static bool RowOk(int? row, string at, int? headerRow, List<string> errors)
    {
        if (row is null)
        {
            errors.Add($"{at} is required.");
            return false;
        }
        if (row <= 0)
        {
            errors.Add($"{at} ({row}) must be a positive integer.");
            return false;
        }
        if (headerRow is not null && row <= headerRow)
        {
            errors.Add($"{at} ({row}) must be below headerRow ({headerRow}).");
            return false;
        }
        return true;
    }

    private static void ValidateName(string? name, string at, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(name))
            errors.Add($"{at}.expectedName must not be empty.");
        else if (!string.Equals(name, name.Trim(), StringComparison.Ordinal))
            errors.Add($"{at}.expectedName '{name}' must not start or end with whitespace.");
    }

    private static string OneOf(IReadOnlyCollection<string> values) =>
        values.Count == 1 ? $"'{values.First()}'" : "one of " + string.Join(", ", values.Select(v => $"'{v}'"));

    private static string Show(string? value) => value is null ? "nothing" : $"'{value}'";
}
