using System.Text.RegularExpressions;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.InformationSharingAgreementsValidation;

// ── IsaStructure — the structure definition of one ISA ("Information sharing agreements") worksheet ──
//
// One file per reference year (configs/isa-v01.json describes the 2025 template) states every
// worksheet fact once: the sheet name, the title cell and the agreement table (header row, first and
// last data row, role → column letter + header). It holds STRUCTURE ONLY — task settings (severity
// overrides) are node parameters of the workflow task.
//
// The title and the table's header row feed the worksheet-structure gate (Fatal, the run continues).
// The sheet has no label cells, so there is no label gate.
//
// Same shape as GrossCostsLossesValidation/GclStructure without fields and totals (duplicate-and-defer,
// user decision 2026-12-18: extract the shared simple-table code when Entities in scope arrives).
public sealed class IsaStructure
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    public int? FormatVersion { get; init; }
    public string? SheetName { get; init; }
    public IsaTitleSpec? Title { get; init; }
    public IsaTableSpec? Table { get; init; }

    public const string QuestionnaireId = "isa";
    public const int SupportedFormatVersion = 1;

    /// <summary>The worksheet-structure schema reference this file describes, e.g. ("isa","v01").</summary>
    public WorksheetSchemaRef SchemaRef => new(Questionnaire!, Version!);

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

        int? titleRow = null;
        if (Title is null)
            errors.Add("title is required.");
        else
        {
            CheckColumn(errors, "title.column", Title.Column);
            if (CheckRow(errors, "title.row", Title.Row))
                titleRow = Title.Row!.Value;
            if (Title.Text is null)
                errors.Add("title.text is required (use \"\" for a blank title cell).");
        }

        ValidateTable(errors, titleRow);
        return errors;
    }

    private void ValidateTable(List<string> errors, int? titleRow)
    {
        if (Table is null)
        {
            errors.Add("table is required.");
            return;
        }

        var headerOk = CheckRow(errors, "table.headerRow", Table.HeaderRow);
        var firstOk  = CheckRow(errors, "table.firstRow", Table.FirstRow);
        var lastOk   = CheckRow(errors, "table.lastRow", Table.LastRow);
        if (headerOk && firstOk && Table.FirstRow <= Table.HeaderRow)
            errors.Add($"table.firstRow ({Table.FirstRow}) must be below table.headerRow ({Table.HeaderRow}).");
        if (firstOk && lastOk && Table.LastRow < Table.FirstRow)
            errors.Add($"table.lastRow ({Table.LastRow}) must not be above table.firstRow ({Table.FirstRow}).");
        if (headerOk && titleRow is { } tr && tr >= Table.HeaderRow)
            errors.Add($"title.row ({tr}) must be above table.headerRow ({Table.HeaderRow}).");

        if (Table.Columns is null)
        {
            errors.Add("table.columns is required.");
            return;
        }

        var columnsOk = true;
        foreach (var (role, spec) in Table.Columns.Roles())
        {
            var at = $"table.columns.{role}";
            if (spec is null)
            {
                errors.Add($"{at} is required.");
                columnsOk = false;
                continue;
            }
            if (!CheckColumn(errors, $"{at}.column", spec.Column))
                columnsOk = false;
            if (spec.Header is null)
                errors.Add($"{at}.header is required (use \"\" for a blank header cell).");
            if (spec.AcceptedVariants is not null && spec.AcceptedVariants.Any(v => v is null))
                errors.Add($"{at}.acceptedVariants must not contain null.");
        }

        if (columnsOk)
        {
            var letters = Table.Columns.Roles().Select(r => r.Spec!.Column!.ToUpperInvariant()).ToList();
            if (letters.Distinct().Count() != letters.Count)
                errors.Add("table.columns letters must be distinct.");
        }
    }

    /// <summary>
    /// The header check of a validated file as the worksheet-structure gate consumes it: the title
    /// cell (its own row) and every table column's header on <see cref="IsaTableSpec.HeaderRow"/>.
    /// </summary>
    public WorksheetStructureSchema ToWorksheetSchema()
    {
        var columns = new List<WorksheetSchemaColumn>
        {
            new(Title!.Column!.ToUpperInvariant(), Title.Row, Title.Text!, AcceptedVariants: null),
        };
        columns.AddRange(Table!.Columns!.Roles()
            .Select(r => r.Spec!)
            .OrderBy(s => s.Column!.Length)
            .ThenBy(s => s.Column!.ToUpperInvariant(), StringComparer.Ordinal)
            .Select(s => new WorksheetSchemaColumn(
                Column: s.Column!.ToUpperInvariant(),
                Row: null,
                CanonicalHeader: s.Header!,
                AcceptedVariants: s.AcceptedVariants)));

        return new WorksheetStructureSchema(
            SchemaFormatVersion: FormatVersion!.Value,
            Questionnaire: Questionnaire!,
            QuestionnaireVersion: Version!,
            SheetName: SheetName!,
            HeaderRow: Table.HeaderRow!.Value,
            Columns: columns);
    }

    private static bool CheckColumn(List<string> errors, string at, string? column)
    {
        if (string.IsNullOrWhiteSpace(column))
        {
            errors.Add($"{at} must not be empty.");
            return false;
        }
        if (!ColumnLetterPattern.IsMatch(column))
        {
            errors.Add($"{at} must be a valid column letter (e.g. 'A', 'AA').");
            return false;
        }
        return true;
    }

    private static bool CheckRow(List<string> errors, string at, int? row)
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
        return true;
    }

    private static readonly Regex ColumnLetterPattern = new(@"^[A-Za-z]+$", RegexOptions.Compiled);

    private static string Show(string? value) => value is null ? "nothing" : $"'{value}'";
}

/// <summary>The title cell and the text expected in it ("" for a blank cell).</summary>
public sealed class IsaTitleSpec
{
    public string? Column { get; init; }
    public int? Row { get; init; }
    public string? Text { get; init; }
}

/// <summary>The agreement table: header row, data rows <see cref="FirstRow"/>..<see cref="LastRow"/>, columns.</summary>
public sealed class IsaTableSpec
{
    public int? HeaderRow { get; init; }
    public int? FirstRow { get; init; }
    public int? LastRow { get; init; }
    public IsaTableColumns? Columns { get; init; }
}

/// <summary>
/// The role → column declarations of the agreement table. One property per role, so strict loading
/// rejects an unknown role name. All four roles are required.
/// </summary>
public sealed class IsaTableColumns
{
    public IsaColumnSpec? Name { get; init; }
    public IsaColumnSpec? ValidationDate { get; init; }
    public IsaColumnSpec? CessationDate { get; init; }
    public IsaColumnSpec? Scope { get; init; }

    /// <summary>Every role with its declaration (null when absent), in a fixed order.</summary>
    public IEnumerable<(string Role, IsaColumnSpec? Spec)> Roles()
    {
        yield return ("name", Name);
        yield return ("validationDate", ValidationDate);
        yield return ("cessationDate", CessationDate);
        yield return ("scope", Scope);
    }
}

/// <summary>
/// One table column: its letter and the header text expected on the table's header row ("" for a
/// blank header cell). <see cref="AcceptedVariants"/> lists further header texts that also match.
/// </summary>
public sealed class IsaColumnSpec
{
    public string? Column { get; init; }
    public string? Header { get; init; }
    public IReadOnlyList<string>? AcceptedVariants { get; init; }
}

/// <summary>
/// Loads an ISA structure file strictly: unknown properties and roles are rejected, every error is
/// collected, and the file must describe the expected ISA version.
/// </summary>
public static class IsaStructureLoader
{
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static IsaStructure Load(string json, string expectedVersion) =>
        ConfigLoader.Load<IsaStructure>(json, s => s.Validate(expectedVersion));
}
