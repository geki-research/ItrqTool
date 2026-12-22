using System.Text.RegularExpressions;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.GrossCostsLossesValidation;

// ── GclStructure — the structure definition of one GCL ("Gross costs and losses") worksheet ──
//
// One file per reference year (configs/gcl-v01.json describes the 2025 template, configs/gcl-v02.json the
// 2025H2-2026H1 template) states every worksheet fact once: the sheet name, the title cell, the
// header-block fields (label in the label column, value in the value column), the totals row (label cell;
// v01: the totals sit in the table's gross costs and recoveries columns on that row; v02: each total's
// cell is named by its address) and the incident table (header row, first and last data row, role →
// column letter + header; v02 splits the incident reference and adds the entity codes). It holds
// STRUCTURE ONLY — task settings (severity overrides) are node parameters of the workflow task.
//
// The title and the table's header row feed the worksheet-structure gate (Fatal, the run continues);
// the field labels and the totals label feed GclLabelGate (Fatal, halts): they say which row holds
// which field.
//
// Same shape as RiskLevelExposureValidation/RleStructure (duplicate-and-defer, user decision
// 2026-12-18: the two sheets share little beyond the gate wiring).
public sealed class GclStructure
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    public int? FormatVersion { get; init; }
    public string? SheetName { get; init; }
    public GclTitleSpec? Title { get; init; }
    public GclFieldsSpec? Fields { get; init; }
    public GclTotalsSpec? Totals { get; init; }
    public GclTableSpec? Table { get; init; }

    public const string QuestionnaireId = "gcl";
    public const int SupportedFormatVersion = 1;
    public static readonly IReadOnlyList<string> SupportedVersions = ["v01", "v02"];

    /// <summary>True for a v02 file (the totals cells are named by address).</summary>
    public bool IsV02 => string.Equals(Version, "v02", StringComparison.Ordinal);

    /// <summary>The table roles of this file's version, in column order (see <see cref="GclTableColumns.Roles"/>).</summary>
    public IEnumerable<(string Role, GclColumnSpec? Spec)> TableRoles() => Table!.Columns!.Roles(Version!);

    /// <summary>The upper-case letters of every table column but the incident number (a row is used when one holds content).</summary>
    public IReadOnlyList<string> DataColumns() =>
        TableRoles().Where(r => r.Role != GclTableColumns.NumberRole)
            .Select(r => r.Spec!.Column!.ToUpperInvariant()).ToList();

    /// <summary>The cell of the total gross costs: v02 its configured address, v01 the gross-costs column on the totals row.</summary>
    public (string Column, int Row) TotalsGrossCell() =>
        IsV02 ? GclTotalsSpec.Parse(Totals!.GrossCostsCell!)!.Value
              : (Table!.Columns!.GrossCosts!.Column!.ToUpperInvariant(), Totals!.Row!.Value);

    /// <summary>The cell of the total recoveries: v02 its configured address, v01 the recoveries column on the totals row.</summary>
    public (string Column, int Row) TotalsRecoveriesCell() =>
        IsV02 ? GclTotalsSpec.Parse(Totals!.RecoveriesCell!)!.Value
              : (Table!.Columns!.Recoveries!.Column!.ToUpperInvariant(), Totals!.Row!.Value);

    /// <summary>The worksheet-structure schema reference this file describes, e.g. ("gcl","v01").</summary>
    public WorksheetSchemaRef SchemaRef => new(Questionnaire!, Version!);

    /// <summary>Structural rules for a file that must describe <paramref name="expectedVersion"/>.</summary>
    public IReadOnlyList<string> Validate(string expectedVersion)
    {
        var errors = new List<string>();

        if (!string.Equals(Questionnaire, QuestionnaireId, StringComparison.Ordinal))
            errors.Add($"questionnaire must be '{QuestionnaireId}' (found {Show(Questionnaire)}).");
        if (!SupportedVersions.Contains(expectedVersion, StringComparer.Ordinal))
            throw new ArgumentException($"GCL version '{expectedVersion}' is not supported.", nameof(expectedVersion));
        if (!string.Equals(Version, expectedVersion, StringComparison.Ordinal))
            errors.Add($"version must be '{expectedVersion}' (found {Show(Version)}).");
        if (FormatVersion is null)
            errors.Add("formatVersion is required.");
        else if (FormatVersion != SupportedFormatVersion)
            errors.Add($"formatVersion {FormatVersion} is not supported (expected {SupportedFormatVersion}).");
        if (string.IsNullOrWhiteSpace(SheetName))
            errors.Add("sheetName is required.");

        // Rows used by the title, the fields and the totals; each must lie above the table header.
        var rowsAbove = new List<(string At, int Row)>();

        if (Title is null)
            errors.Add("title is required.");
        else
        {
            CheckColumn(errors, "title.column", Title.Column);
            if (CheckRow(errors, "title.row", Title.Row))
                rowsAbove.Add(("title.row", Title.Row!.Value));
            if (Title.Text is null)
                errors.Add("title.text is required (use \"\" for a blank title cell).");
        }

        if (Fields is null)
            errors.Add("fields is required.");
        else
        {
            var labelOk = CheckColumn(errors, "fields.labelColumn", Fields.LabelColumn);
            var valueOk = CheckColumn(errors, "fields.valueColumn", Fields.ValueColumn);
            if (labelOk && valueOk &&
                string.Equals(Fields.LabelColumn, Fields.ValueColumn, StringComparison.OrdinalIgnoreCase))
                errors.Add("fields.labelColumn and fields.valueColumn must differ.");
            foreach (var (role, spec) in Fields.Roles())
            {
                var at = $"fields.{role}";
                if (spec is null)
                {
                    errors.Add($"{at} is required.");
                    continue;
                }
                if (CheckRow(errors, $"{at}.row", spec.Row))
                    rowsAbove.Add(($"{at}.row", spec.Row!.Value));
                CheckLabel(errors, $"{at}.label", spec.Label);
            }
        }

        if (Totals is null)
            errors.Add("totals is required.");
        else
        {
            CheckColumn(errors, "totals.labelColumn", Totals.LabelColumn);
            if (CheckRow(errors, "totals.row", Totals.Row))
                rowsAbove.Add(("totals.row", Totals.Row!.Value));
            CheckLabel(errors, "totals.label", Totals.Label);
        }

        var duplicateRows = rowsAbove.GroupBy(r => r.Row).Where(g => g.Count() > 1).ToList();
        foreach (var g in duplicateRows)
            errors.Add($"{string.Join(", ", g.Select(r => r.At))} name the same row ({g.Key}); each must have its own row.");

        var totalsCells = Totals is null ? [] : ValidateTotalsCells(errors, expectedVersion);
        ValidateTable(errors, rowsAbove, expectedVersion, totalsCells);
        return errors;
    }

    // v02: each total's cell is named by its address (user decision 2026-12-22: configurable, the 2025H2-2026H1
    // template keeps them at E7/F7 although the amount columns moved to F/G). v01: not part of the file.
    private List<(string At, string Column, int Row)> ValidateTotalsCells(List<string> errors, string expectedVersion)
    {
        var cells = new List<(string At, string Column, int Row)>();
        foreach (var (at, address) in new[] { ("totals.grossCostsCell", Totals!.GrossCostsCell), ("totals.recoveriesCell", Totals.RecoveriesCell) })
        {
            if (expectedVersion != "v02")
            {
                if (address is not null)
                    errors.Add($"{at} is not part of GCL {expectedVersion}.");
                continue;
            }
            if (string.IsNullOrWhiteSpace(address))
            {
                errors.Add($"{at} is required.");
                continue;
            }
            if (GclTotalsSpec.Parse(address) is not { } cell)
            {
                errors.Add($"{at} '{address}' must be a single cell address (e.g. 'E7').");
                continue;
            }
            cells.Add((at, cell.Column, cell.Row));
        }
        if (cells.Count == 2 && cells[0].Column == cells[1].Column)
            errors.Add($"totals.grossCostsCell and totals.recoveriesCell must be in different columns.");

        // Cells the totals must not take: the title, the field labels and values, the totals label.
        var taken = new List<(string At, string Column, int Row)>();
        if (Title is { Row: > 0 } && !string.IsNullOrWhiteSpace(Title.Column))
            taken.Add(("title", Title.Column.ToUpperInvariant(), Title.Row.Value));
        if (Fields is not null)
            foreach (var (role, spec) in Fields.Roles())
            {
                if (spec?.Row is not > 0) continue;
                if (!string.IsNullOrWhiteSpace(Fields.LabelColumn))
                    taken.Add(($"fields.{role} label", Fields.LabelColumn.ToUpperInvariant(), spec.Row.Value));
                if (!string.IsNullOrWhiteSpace(Fields.ValueColumn))
                    taken.Add(($"fields.{role} value", Fields.ValueColumn.ToUpperInvariant(), spec.Row.Value));
            }
        if (Totals!.Row is > 0 && !string.IsNullOrWhiteSpace(Totals.LabelColumn))
            taken.Add(("totals label", Totals.LabelColumn.ToUpperInvariant(), Totals.Row.Value));
        foreach (var c in cells)
            foreach (var t in taken.Where(t => t.Column == c.Column && t.Row == c.Row))
                errors.Add($"{c.At} ({c.Column}{c.Row}) is the cell of the {t.At}.");
        return cells;
    }

    private void ValidateTable(
        List<string> errors, List<(string At, int Row)> rowsAbove, string expectedVersion,
        List<(string At, string Column, int Row)> totalsCells)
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
        if (headerOk)
        {
            foreach (var (at, row) in rowsAbove.Where(r => r.Row >= Table.HeaderRow))
                errors.Add($"{at} ({row}) must be above table.headerRow ({Table.HeaderRow}).");
            foreach (var (at, column, row) in totalsCells.Where(c => c.Row >= Table.HeaderRow))
                errors.Add($"{at} ({column}{row}) must be above table.headerRow ({Table.HeaderRow}).");
        }

        if (Table.Columns is null)
        {
            errors.Add("table.columns is required.");
            return;
        }

        var columnsOk = true;
        var versionRoles = Table.Columns.Roles(expectedVersion).Select(r => r.Role).ToHashSet(StringComparer.Ordinal);
        foreach (var (role, spec) in Table.Columns.AllRoles().Where(r => !versionRoles.Contains(r.Role)))
            if (spec is not null)
            {
                errors.Add($"table.columns.{role} is not part of GCL {expectedVersion}.");
                columnsOk = false;
            }
        foreach (var (role, spec) in Table.Columns.Roles(expectedVersion))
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
            var letters = Table.Columns.Roles(expectedVersion).Select(r => r.Spec!.Column!.ToUpperInvariant()).ToList();
            if (letters.Distinct().Count() != letters.Count)
                errors.Add("table.columns letters must be distinct.");
        }
    }

    /// <summary>
    /// The header check of a validated file as the worksheet-structure gate consumes it: the title
    /// cell (its own row) and every table column's header on <see cref="GclTableSpec.HeaderRow"/>.
    /// </summary>
    public WorksheetStructureSchema ToWorksheetSchema()
    {
        var columns = new List<WorksheetSchemaColumn>
        {
            new(Title!.Column!.ToUpperInvariant(), Title.Row, Title.Text!, AcceptedVariants: null),
        };
        columns.AddRange(TableRoles()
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

    private static void CheckLabel(List<string> errors, string at, string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
            errors.Add($"{at} must not be empty.");
        else if (!string.Equals(label, label.Trim(), StringComparison.Ordinal))
            errors.Add($"{at} '{label}' must not start or end with whitespace.");
    }

    private static readonly Regex ColumnLetterPattern = new(@"^[A-Za-z]+$", RegexOptions.Compiled);

    private static string Show(string? value) => value is null ? "nothing" : $"'{value}'";
}

/// <summary>The title cell and the text expected in it ("" for a blank cell).</summary>
public sealed class GclTitleSpec
{
    public string? Column { get; init; }
    public int? Row { get; init; }
    public string? Text { get; init; }
}

/// <summary>
/// The header-block fields: each field's label sits in <see cref="LabelColumn"/> and its value in
/// <see cref="ValueColumn"/> on the field's row. All four fields are required; the comments field is
/// gated by its label but its value is not checked.
/// </summary>
public sealed class GclFieldsSpec
{
    public string? LabelColumn { get; init; }
    public string? ValueColumn { get; init; }
    public GclFieldSpec? ReferenceYear { get; init; }
    public GclFieldSpec? YearType { get; init; }
    public GclFieldSpec? ReferencePeriod { get; init; }
    public GclFieldSpec? Comments { get; init; }

    /// <summary>Every field with its declaration (null when absent), in a fixed order.</summary>
    public IEnumerable<(string Role, GclFieldSpec? Spec)> Roles()
    {
        yield return ("referenceYear", ReferenceYear);
        yield return ("yearType", YearType);
        yield return ("referencePeriod", ReferencePeriod);
        yield return ("comments", Comments);
    }
}

/// <summary>One header-block field: its row and the label expected in the label column.</summary>
public sealed class GclFieldSpec
{
    public int? Row { get; init; }
    public string? Label { get; init; }
}

/// <summary>
/// The totals row: its label cell (<see cref="LabelColumn"/><see cref="Row"/>). v01: the totals themselves
/// sit in the table's gross-costs and recoveries columns on this row. v02: <see cref="GrossCostsCell"/> and
/// <see cref="RecoveriesCell"/> name each total's cell (e.g. <c>"E7"</c>), in different columns.
/// </summary>
public sealed class GclTotalsSpec
{
    public int? Row { get; init; }
    public string? LabelColumn { get; init; }
    public string? Label { get; init; }
    /// <summary>v02 only: the address of the total gross costs.</summary>
    public string? GrossCostsCell { get; init; }
    /// <summary>v02 only: the address of the total recoveries.</summary>
    public string? RecoveriesCell { get; init; }

    /// <summary>A single-cell A1 address (e.g. <c>E7</c>, case ignored) as (upper-case column, row); null otherwise.</summary>
    public static (string Column, int Row)? Parse(string address)
    {
        var m = CellAddressPattern.Match(address);
        if (!m.Success || !int.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var row) || row <= 0)
            return null;
        return (m.Groups[1].Value.ToUpperInvariant(), row);
    }

    private static readonly Regex CellAddressPattern = new(@"^([A-Za-z]{1,3})([0-9]{1,7})$", RegexOptions.Compiled);
}

/// <summary>The incident table: header row, data rows <see cref="FirstRow"/>..<see cref="LastRow"/>, columns.</summary>
public sealed class GclTableSpec
{
    public int? HeaderRow { get; init; }
    public int? FirstRow { get; init; }
    public int? LastRow { get; init; }
    public GclTableColumns? Columns { get; init; }
}

/// <summary>
/// The role → column declarations of the incident table. One property per role, so strict loading
/// rejects an unknown role name. Every role of the file's version is required; a role of the other
/// version is rejected. v01: number, submissionDate, incidentReference, grossCosts, recoveries. v02:
/// number, submissionDate, feIncidentReference, caIncidentReference, grossCosts, recoveries,
/// submittingEntityCode, affectedEntityLei.
/// </summary>
public sealed class GclTableColumns
{
    public const string NumberRole = "number";

    public GclColumnSpec? Number { get; init; }
    public GclColumnSpec? SubmissionDate { get; init; }
    /// <summary>v01 only: the incident reference number.</summary>
    public GclColumnSpec? IncidentReference { get; init; }
    /// <summary>v02 only: the incident reference code provided by the financial entity (field 2.1).</summary>
    public GclColumnSpec? FeIncidentReference { get; init; }
    /// <summary>v02 only: the incident reference code provided by the competent authority (field 3.1).</summary>
    public GclColumnSpec? CaIncidentReference { get; init; }
    public GclColumnSpec? GrossCosts { get; init; }
    public GclColumnSpec? Recoveries { get; init; }
    /// <summary>v02 only: the identification code of the entity submitting the report (field 1.3).</summary>
    public GclColumnSpec? SubmittingEntityCode { get; init; }
    /// <summary>v02 only: the LEI of the financial entity affected (field 1.6).</summary>
    public GclColumnSpec? AffectedEntityLei { get; init; }

    /// <summary>The roles of <paramref name="version"/> with their declarations (null when absent), in a fixed order.</summary>
    public IEnumerable<(string Role, GclColumnSpec? Spec)> Roles(string version = "v01")
    {
        yield return (NumberRole, Number);
        yield return ("submissionDate", SubmissionDate);
        if (version == "v02")
        {
            yield return ("feIncidentReference", FeIncidentReference);
            yield return ("caIncidentReference", CaIncidentReference);
        }
        else
            yield return ("incidentReference", IncidentReference);
        yield return ("grossCosts", GrossCosts);
        yield return ("recoveries", Recoveries);
        if (version == "v02")
        {
            yield return ("submittingEntityCode", SubmittingEntityCode);
            yield return ("affectedEntityLei", AffectedEntityLei);
        }
    }

    /// <summary>Every role of every version (to reject the roles of the other version).</summary>
    public IEnumerable<(string Role, GclColumnSpec? Spec)> AllRoles() =>
        Roles("v01").Concat(Roles("v02")).DistinctBy(r => r.Role);
}

/// <summary>
/// One table column: its letter and the header text expected on the table's header row ("" for a
/// blank header cell). <see cref="AcceptedVariants"/> lists further header texts that also match.
/// </summary>
public sealed class GclColumnSpec
{
    public string? Column { get; init; }
    public string? Header { get; init; }
    public IReadOnlyList<string>? AcceptedVariants { get; init; }
}

/// <summary>
/// Loads a GCL structure file strictly: unknown properties and roles are rejected, every error is
/// collected, and the file must describe the expected GCL version.
/// </summary>
public static class GclStructureLoader
{
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static GclStructure Load(string json, string expectedVersion) =>
        ConfigLoader.Load<GclStructure>(json, s => s.Validate(expectedVersion));
}
