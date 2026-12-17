using System.Text.RegularExpressions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.GeneralData;

// ── GdStructure — the single structure definition of one GD worksheet version ──
//
// One file per shipped GD version (configs/gd-v01.json, configs/gd-v02.json) states every worksheet
// fact exactly once: the sheet name, the header row, each role's column letter together with the
// header text expected above it, and the declared sections. It holds STRUCTURE ONLY — task settings
// (deviation threshold, M triggers, severity overrides) are node parameters of the workflow task
// (see ValidationTaskSettings).
//
// It replaces, for GD validation, the pair schemas/gd-v0x.structure.json (headers, read by the
// worksheet-structure gate) + configs/gd-v0x-validation-config.json (letters + sections + settings,
// read by the parser and checks), which stated the sheet name and column letters twice with nothing
// keeping them in step. Those legacy files remain for GD inject only, until it migrates.
//
// The mappers produce the EXISTING runtime types — GdV01Config / GdV02Config (unchanged parser,
// profile, patcher, aligner and checks) and WorksheetStructureSchema (unchanged verification
// strategy) — so a structure file equal to the legacy pair yields byte-identical findings.
public sealed class GdStructure
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    public int? FormatVersion { get; init; }
    public string? SheetName { get; init; }
    public int? HeaderRow { get; init; }
    public GdStructureColumns? Columns { get; init; }
    public IReadOnlyList<GdSectionSpec>? Sections { get; init; }

    public const string QuestionnaireId = "gd";
    public const int SupportedFormatVersion = 1;

    /// <summary>The worksheet-structure schema reference this file describes, e.g. ("gd","v02").</summary>
    public WorksheetSchemaRef SchemaRef => new(Questionnaire!, Version!);

    /// <summary>
    /// Structural rules for a file that must describe <paramref name="expectedVersion"/>. Role and
    /// letter errors use the file's own role names; section and sheet rules are the ones the GD config
    /// has always applied (reused from <see cref="GdV01Config.Validate"/> / <see cref="GdV02Config.Validate"/>).
    /// </summary>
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
        if (HeaderRow is null)
            errors.Add("headerRow is required.");
        else if (HeaderRow <= 0)
            errors.Add($"headerRow ({HeaderRow}) must be a positive integer.");
        if (Sections is null)
            errors.Add("sections is required.");

        if (Columns is null)
        {
            errors.Add("columns is required.");
            return errors;
        }

        var hasHowExplanation = string.Equals(expectedVersion, "v02", StringComparison.Ordinal);
        var columnsOk = true;
        foreach (var (role, spec) in Columns.Roles())
        {
            var required = role != GdStructureColumns.HowExplanationRole || hasHowExplanation;
            if (!required)
            {
                if (spec is not null)
                {
                    errors.Add($"columns.{role} is not part of GD {expectedVersion}.");
                    columnsOk = false;
                }
                continue;
            }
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
            var letters = Columns.Roles()
                .Where(r => r.Spec is not null)
                .Select(r => r.Spec!.Column!.ToUpperInvariant())
                .ToList();
            if (letters.Distinct().Count() != letters.Count)
                errors.Add("Column letters must be distinct.");
        }

        // Sheet name + section rules: the same rules the GD config has always enforced. Only reached
        // when every role is well-formed, so the reused Validate() reports nothing about letters.
        if (errors.Count == 0)
            errors.AddRange(hasHowExplanation
                ? ToV02Config(0, [], NoOverrides).Validate()
                : ToV01Config(0, NoOverrides).Validate());

        return errors;
    }

    /// <summary>Maps a validated v01 file plus task settings to the GD v01 runtime config.</summary>
    public GdV01Config ToV01Config(
        double deviationThreshold, IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        double deviationMinimumValue = 0)
    {
        var c = Columns!;
        return new GdV01Config
        {
            QuestionNumberColumn       = c.QuestionNumber!.Column!,
            TextColumn                 = c.Text!.Column!,
            GuidanceColumn             = c.Guidance!.Column!,
            RequestedTypeColumn        = c.RequestedType!.Column!,
            PreviousAnswerColumn       = c.PreviousAnswer!.Column!,
            AnswerColumn               = c.Answer!.Column!,
            RequestedExplanationColumn = c.RequestedExplanation!.Column!,
            PreviousExplanationColumn  = c.PreviousExplanation!.Column!,
            CurrentExplanationColumn   = c.CurrentExplanation!.Column!,
            MaterialChangeColumn       = c.MaterialChange!.Column!,
            ProvidedByColumn           = c.ProvidedBy!.Column!,
            XrefIdColumn               = c.XrefId!.Column!,
            SheetName                  = SheetName ?? "",
            Sections                   = Sections ?? [],
            DeviationThreshold         = deviationThreshold,
            DeviationMinimumValue      = deviationMinimumValue,
            SeverityOverrides          = severityOverrides,
        };
    }

    /// <summary>Maps a validated v02 file plus task settings to the GD v02 runtime config.</summary>
    public GdV02Config ToV02Config(
        double deviationThreshold,
        IReadOnlyList<string> materialChangeExplanationTriggers,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        double deviationMinimumValue = 0)
    {
        var c = Columns!;
        return new GdV02Config
        {
            QuestionNumberColumn       = c.QuestionNumber!.Column!,
            TextColumn                 = c.Text!.Column!,
            GuidanceColumn             = c.Guidance!.Column!,
            RequestedTypeColumn        = c.RequestedType!.Column!,
            PreviousAnswerColumn       = c.PreviousAnswer!.Column!,
            AnswerColumn               = c.Answer!.Column!,
            RequestedExplanationColumn = c.RequestedExplanation!.Column!,
            PreviousExplanationColumn  = c.PreviousExplanation!.Column!,
            CurrentExplanationColumn   = c.CurrentExplanation!.Column!,
            MaterialChangeColumn       = c.MaterialChange!.Column!,
            HowExplanationColumn       = c.HowExplanation!.Column!,
            ProvidedByColumn           = c.ProvidedBy!.Column!,
            XrefIdColumn               = c.XrefId!.Column!,
            SheetName                  = SheetName ?? "",
            Sections                   = Sections ?? [],
            DeviationThreshold         = deviationThreshold,
            DeviationMinimumValue      = deviationMinimumValue,
            MaterialChangeExplanationTriggers = materialChangeExplanationTriggers,
            SeverityOverrides          = severityOverrides,
        };
    }

    /// <summary>
    /// The header check of a validated file as the worksheet-structure gate consumes it: every
    /// declared role's letter and expected header at <see cref="HeaderRow"/>, ordered by column index
    /// (A…Z, AA…) — the order the legacy schema files list them in, which fixes the order of
    /// addresses in a mismatch finding.
    /// </summary>
    public WorksheetStructureSchema ToWorksheetSchema() =>
        new(
            SchemaFormatVersion: FormatVersion!.Value,
            Questionnaire: Questionnaire!,
            QuestionnaireVersion: Version!,
            SheetName: SheetName!,
            HeaderRow: HeaderRow!.Value,
            Columns: Columns!.Roles()
                .Where(r => r.Spec is not null)
                .Select(r => r.Spec!)
                .OrderBy(s => s.Column!.Length)
                .ThenBy(s => s.Column!.ToUpperInvariant(), StringComparer.Ordinal)
                .Select(s => new WorksheetSchemaColumn(
                    Column: s.Column!,
                    Row: null,
                    CanonicalHeader: s.Header!,
                    AcceptedVariants: s.AcceptedVariants))
                .ToList());

    private static readonly IReadOnlyDictionary<string, FindingEvaluation> NoOverrides =
        new Dictionary<string, FindingEvaluation>();

    private static readonly Regex ColumnLetterPattern = new(@"^[A-Za-z]+$", RegexOptions.Compiled);

    private static string Show(string? value) => value is null ? "nothing" : $"'{value}'";
}

/// <summary>
/// The role → column declarations of a GD structure file. One property per role, so strict loading
/// rejects an unknown role name; <see cref="HowExplanation"/> exists in v02 only.
/// </summary>
public sealed class GdStructureColumns
{
    public const string HowExplanationRole = "howExplanation";

    public GdColumnSpec? QuestionNumber { get; init; }
    public GdColumnSpec? Text { get; init; }
    public GdColumnSpec? Guidance { get; init; }
    public GdColumnSpec? RequestedType { get; init; }
    public GdColumnSpec? PreviousAnswer { get; init; }
    public GdColumnSpec? Answer { get; init; }
    public GdColumnSpec? RequestedExplanation { get; init; }
    public GdColumnSpec? PreviousExplanation { get; init; }
    public GdColumnSpec? CurrentExplanation { get; init; }
    public GdColumnSpec? MaterialChange { get; init; }
    public GdColumnSpec? HowExplanation { get; init; }
    public GdColumnSpec? ProvidedBy { get; init; }
    public GdColumnSpec? XrefId { get; init; }

    /// <summary>Every role with its declaration (null when absent), in a fixed order.</summary>
    public IEnumerable<(string Role, GdColumnSpec? Spec)> Roles()
    {
        yield return ("questionNumber", QuestionNumber);
        yield return ("text", Text);
        yield return ("guidance", Guidance);
        yield return ("requestedType", RequestedType);
        yield return ("previousAnswer", PreviousAnswer);
        yield return ("answer", Answer);
        yield return ("requestedExplanation", RequestedExplanation);
        yield return ("previousExplanation", PreviousExplanation);
        yield return ("currentExplanation", CurrentExplanation);
        yield return ("materialChange", MaterialChange);
        yield return (HowExplanationRole, HowExplanation);
        yield return ("providedBy", ProvidedBy);
        yield return ("xrefId", XrefId);
    }
}

/// <summary>
/// One role's column: its letter and the header text expected in that column on the header row
/// ("" for a blank header cell). <see cref="AcceptedVariants"/> lists further header texts that also
/// match (optional; same semantics as the legacy schema files).
/// </summary>
public sealed class GdColumnSpec
{
    public string? Column { get; init; }
    public string? Header { get; init; }
    public IReadOnlyList<string>? AcceptedVariants { get; init; }
}
