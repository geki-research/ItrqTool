using System.Text.RegularExpressions;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.RiskLevelExposureValidation;

// ── RleStructure — the structure definition of one RLE ("IT Risk Level Assessment") worksheet ──
//
// One file per reference year (configs/rle-v01.json describes the 2025 template) states every
// worksheet fact once: the sheet name, the header row, each role's column letter with the header
// text expected above it, and the domains. It holds STRUCTURE ONLY — task settings (severity
// overrides) are node parameters of the workflow task.
//
// Each domain is two rows: row n holds the domain name in the domain column (D); row n+1 holds the
// previous answer (E), previous explanation (F), current answer (G), current explanation (H) and
// provided-by (K). The headers name the reference period (D2), so the file is per reference year; the
// validation task reads the previous response with its own file.
//
// Same shape as GeneralData/GdStructure (duplicate-and-defer: the shared shape is extracted once a
// second small sheet shows what is common).
public sealed class RleStructure
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    public int? FormatVersion { get; init; }
    public string? SheetName { get; init; }
    public int? HeaderRow { get; init; }
    public RleStructureColumns? Columns { get; init; }
    public IReadOnlyList<RleDomainSpec?>? Domains { get; init; }

    public const string QuestionnaireId = "rle";
    public const int SupportedFormatVersion = 1;

    /// <summary>The worksheet-structure schema reference this file describes, e.g. ("rle","v01").</summary>
    public WorksheetSchemaRef SchemaRef => new(Questionnaire!, Version!);

    /// <summary>The configured domains of a validated file, in file order.</summary>
    public IReadOnlyList<RleDomainSpec> DomainList => Domains!.Select(d => d!).ToList();

    /// <summary>Structural rules for a file that must describe <paramref name="expectedVersion"/>.</summary>
    public IReadOnlyList<string> Validate(string expectedVersion)
    {
        var errors = new List<string>();

        if (!string.Equals(Questionnaire, QuestionnaireId, StringComparison.Ordinal))
            errors.Add($"questionnaire must be '{QuestionnaireId}' (found {Show(Questionnaire)}).");
        if (!string.Equals(Version, expectedVersion, StringComparison.Ordinal))
            errors.Add($"version must be '{expectedVersion}' (found {Show(Version)}).");
        if (FormatVersion is null)
            errors.Add("formatVersion is required.");
        else if (FormatVersion != SupportedFormatVersion)
            errors.Add($"formatVersion {FormatVersion} is not supported (expected {SupportedFormatVersion}).");
        if (string.IsNullOrWhiteSpace(SheetName))
            errors.Add("sheetName is required.");
        if (HeaderRow is null)
            errors.Add("headerRow is required.");
        else if (HeaderRow <= 0)
            errors.Add($"headerRow ({HeaderRow}) must be a positive integer.");

        ValidateColumns(errors);
        ValidateDomains(errors);
        return errors;
    }

    private void ValidateColumns(List<string> errors)
    {
        if (Columns is null)
        {
            errors.Add("columns is required.");
            return;
        }

        var columnsOk = true;
        foreach (var (role, spec) in Columns.Roles())
        {
            if (spec is null)
            {
                errors.Add($"columns.{role} is required.");
                columnsOk = false;
                continue;
            }
            if (string.IsNullOrWhiteSpace(spec.Column))
            {
                errors.Add($"columns.{role}.column must not be empty.");
                columnsOk = false;
            }
            else if (!ColumnLetterPattern.IsMatch(spec.Column))
            {
                errors.Add($"columns.{role}.column must be a valid column letter (e.g. 'A', 'AA').");
                columnsOk = false;
            }
            if (spec.Header is null)
                errors.Add($"columns.{role}.header is required (use \"\" for a blank header cell).");
            if (spec.AcceptedVariants is not null && spec.AcceptedVariants.Any(v => v is null))
                errors.Add($"columns.{role}.acceptedVariants must not contain null.");
        }

        if (columnsOk)
        {
            var letters = Columns.Roles().Select(r => r.Spec!.Column!.ToUpperInvariant()).ToList();
            if (letters.Distinct().Count() != letters.Count)
                errors.Add("Column letters must be distinct.");
        }
    }

    private void ValidateDomains(List<string> errors)
    {
        if (Domains is null)
        {
            errors.Add("domains is required.");
            return;
        }
        if (Domains.Count == 0)
        {
            errors.Add("domains must list at least one domain.");
            return;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var rows = new HashSet<int>();
        for (var i = 0; i < Domains.Count; i++)
        {
            var d = Domains[i];
            var at = $"domains[{i}]";
            if (d is null)
            {
                errors.Add($"{at} must not be null.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(d.Name))
                errors.Add($"{at}.name must not be empty.");
            else if (!string.Equals(d.Name, d.Name.Trim(), StringComparison.Ordinal))
                errors.Add($"{at}.name '{d.Name}' must not start or end with whitespace.");
            else if (!names.Add(d.Name))
                errors.Add($"{at}.name '{d.Name}' is listed more than once.");

            if (d.Row is null)
                errors.Add($"{at}.row is required.");
            else if (HeaderRow is not null && d.Row <= HeaderRow)
                errors.Add($"{at}.row ({d.Row}) must be below headerRow ({HeaderRow}).");
            else
            {
                // A domain uses its name row and the answer row below it; no two domains may share one.
                if (!rows.Add(d.Row.Value) | !rows.Add(d.Row.Value + 1))
                    errors.Add($"{at}.row ({d.Row}) overlaps another domain's rows (each domain uses its row and the row below).");
            }
        }
    }

    /// <summary>
    /// The header check of a validated file as the worksheet-structure gate consumes it: every role's
    /// letter and expected header at <see cref="HeaderRow"/>, ordered by column index.
    /// </summary>
    public WorksheetStructureSchema ToWorksheetSchema() =>
        new(
            SchemaFormatVersion: FormatVersion!.Value,
            Questionnaire: Questionnaire!,
            QuestionnaireVersion: Version!,
            SheetName: SheetName!,
            HeaderRow: HeaderRow!.Value,
            Columns: Columns!.Roles()
                .Select(r => r.Spec!)
                .OrderBy(s => s.Column!.Length)
                .ThenBy(s => s.Column!.ToUpperInvariant(), StringComparer.Ordinal)
                .Select(s => new WorksheetSchemaColumn(
                    Column: s.Column!.ToUpperInvariant(),
                    Row: null,
                    CanonicalHeader: s.Header!,
                    AcceptedVariants: s.AcceptedVariants))
                .ToList());

    private static readonly Regex ColumnLetterPattern = new(@"^[A-Za-z]+$", RegexOptions.Compiled);

    private static string Show(string? value) => value is null ? "nothing" : $"'{value}'";
}

/// <summary>
/// The role → column declarations of an RLE structure file. One property per role, so strict loading
/// rejects an unknown role name. All six roles are required.
/// </summary>
public sealed class RleStructureColumns
{
    public RleColumnSpec? Domain { get; init; }
    public RleColumnSpec? PreviousAnswer { get; init; }
    public RleColumnSpec? PreviousExplanation { get; init; }
    public RleColumnSpec? Answer { get; init; }
    public RleColumnSpec? Explanation { get; init; }
    public RleColumnSpec? ProvidedBy { get; init; }

    /// <summary>Every role with its declaration (null when absent), in a fixed order.</summary>
    public IEnumerable<(string Role, RleColumnSpec? Spec)> Roles()
    {
        yield return ("domain", Domain);
        yield return ("previousAnswer", PreviousAnswer);
        yield return ("previousExplanation", PreviousExplanation);
        yield return ("answer", Answer);
        yield return ("explanation", Explanation);
        yield return ("providedBy", ProvidedBy);
    }
}

/// <summary>
/// One role's column: its letter and the header text expected in that column on the header row
/// ("" for a blank header cell). <see cref="AcceptedVariants"/> lists further header texts that also
/// match (optional).
/// </summary>
public sealed class RleColumnSpec
{
    public string? Column { get; init; }
    public string? Header { get; init; }
    public IReadOnlyList<string>? AcceptedVariants { get; init; }
}

/// <summary>
/// One domain: <see cref="Row"/> holds its <see cref="Name"/> in the domain column; the answer row is
/// the row below (<see cref="AnswerRow"/>).
/// </summary>
public sealed class RleDomainSpec
{
    public int? Row { get; init; }
    public string? Name { get; init; }

    /// <summary>The row holding the domain's answers (the row below its name).</summary>
    public int AnswerRow => Row!.Value + 1;
}

/// <summary>
/// Loads an RLE structure file strictly: unknown properties and roles are rejected, every error is
/// collected, and the file must describe the expected RLE version.
/// </summary>
public static class RleStructureLoader
{
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static RleStructure Load(string json, string expectedVersion) =>
        ConfigLoader.Load<RleStructure>(json, s => s.Validate(expectedVersion));
}
