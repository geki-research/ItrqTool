using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.RiskLevelQuestionValidationV01;
using ItrqTool.Tasks.RiskLevelQuestionValidationV02;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.QuestionnaireStructure;

// ── RlqStructure — the structure definition of one RLQ ("IT Risk Level Questions") worksheet ──
//
// One file per questionnaire, version and reference year: configs/rlq-v01.json, rlq-v02.json, and the
// entity ED variant rlq-ed-v01.json, rlq-ed-v02.json (questionnaire "rlq-ed": answers for the total,
// Holding and EBOe). Same format as the GD structure files. The text column holds the section names as
// well as the question text; the number has its own column.
//
// It maps to the existing RLQ config types (ToV01Config / ToV02Config) because the RLQ parsers read
// their column letters from them. Read by the identity check and by RLQ validation
// (RiskLevelQuestionValidation_v01/_v02/_v02_prev_v01, questionnaire "rlq" only). RLQ and RLQ-ED inject still read
// their legacy config + schema pairs; the files state the same letters, rows and headers
// (StructureFileLegacyParityTests).
public sealed class RlqStructure
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    public int? FormatVersion { get; init; }
    public string? SheetName { get; init; }
    public int? HeaderRow { get; init; }
    public RlqStructureColumns? Columns { get; init; }
    public IReadOnlyList<StructureSectionSpec?>? Sections { get; init; }

    public const string QuestionnaireId = "rlq";
    public const string EdQuestionnaireId = "rlq-ed";
    public static readonly IReadOnlyList<string> SupportedQuestionnaires = [QuestionnaireId, EdQuestionnaireId];
    public static readonly IReadOnlyList<string> SupportedVersions = ["v01", "v02"];

    /// <summary>The worksheet-structure schema reference this file describes, e.g. ("rlq-ed","v01").</summary>
    public WorksheetSchemaRef SchemaRef => new(Questionnaire!, Version!);

    /// <summary>True for the entity ED variant (three answer columns per year).</summary>
    public bool IsEd => string.Equals(Questionnaire, EdQuestionnaireId, StringComparison.Ordinal);

    /// <summary>
    /// Structural rules. <paramref name="expectedVersion"/> pins the version; null accepts any supported one.
    /// </summary>
    public IReadOnlyList<string> Validate(string? expectedVersion = null)
    {
        var errors = new List<string>();
        StructureRules.ValidateHeaderFields(
            Questionnaire, SupportedQuestionnaires, Version, SupportedVersions, expectedVersion,
            FormatVersion, SheetName, HeaderRow, errors);
        if (errors.Count > 0)
            return errors;   // the role set depends on a valid questionnaire and version

        StructureRules.ValidateColumns(Columns?.Roles(IsEd, Version!), $"{Questionnaire!.ToUpperInvariant()} {Version}", errors);
        StructureRules.ValidateBlocks(null, chaptersAllowed: false, Sections, HeaderRow, errors);
        return errors;
    }

    /// <summary>The parse layout of a validated file: sections only, names read from the text column.</summary>
    public QuestionnaireLayout ToLayout()
    {
        var text = Columns!.Text!.Column!.ToUpperInvariant();
        return new QuestionnaireLayout(
            QuestionTextColumn: text,
            Chapters: [],
            Sections: Sections!.Select(s => new LayoutSection(
                s!.HeaderRow!.Value, s.FirstDataRow!.Value, s.LastDataRow!.Value, text)).ToList());
    }

    /// <summary>Every declared section header with its expected name, in row order.</summary>
    public IReadOnlyList<StructureNameExpectation> NameExpectations() =>
        Sections!.Select(s => new StructureNameExpectation(s!.HeaderRow!.Value, "section", s.ExpectedName!))
            .OrderBy(e => e.Row)
            .ToList();

    /// <summary>Maps a validated v01 file plus task settings to the RLQ v01 runtime config.</summary>
    public RlqV01Config ToV01Config(
        double deviationThreshold, IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        double deviationMinimumValue = 0)
    {
        var c = Columns!;
        return new RlqV01Config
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
            SheetName                  = SheetName!,
            SectionRows                = SectionRows(),
            DeviationThreshold         = deviationThreshold,
            DeviationMinimumValue      = deviationMinimumValue,
            SeverityOverrides          = severityOverrides,
        };
    }

    /// <summary>Maps a validated v02 file plus task settings to the RLQ v02 runtime config.</summary>
    public RlqV02Config ToV02Config(
        double deviationThreshold,
        IReadOnlyList<string> materialChangeExplanationTriggers,
        IReadOnlyDictionary<string, FindingEvaluation> severityOverrides,
        double deviationMinimumValue = 0)
    {
        var c = Columns!;
        return new RlqV02Config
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
            SheetName                  = SheetName!,
            SectionRows                = SectionRows(),
            DeviationThreshold         = deviationThreshold,
            DeviationMinimumValue      = deviationMinimumValue,
            MaterialChangeExplanationTriggers = materialChangeExplanationTriggers,
            SeverityOverrides          = severityOverrides,
        };
    }

    /// <summary>The header check of a validated file as the worksheet-structure gate consumes it.</summary>
    public WorksheetStructureSchema ToWorksheetSchema() =>
        StructureRules.ToWorksheetSchema(Questionnaire!, Version!, SheetName!, HeaderRow!.Value, Columns!.Roles(IsEd, Version!));

    // The "<header>:<first>-<last>" strings of the legacy configs, in file order.
    private IReadOnlyList<string> SectionRows() =>
        Sections!.Select(s => $"{s!.HeaderRow}:{s.FirstDataRow}-{s.LastDataRow}").ToList();
}

/// <summary>
/// The role → column declarations of an RLQ structure file. One property per role, so strict loading
/// rejects an unknown role. <see cref="HowExplanation"/> exists in v02 only; the Holding and EBOe roles in
/// the ED variant only.
/// </summary>
public sealed class RlqStructureColumns
{
    public StructureColumnSpec? QuestionNumber { get; init; }
    public StructureColumnSpec? Text { get; init; }
    public StructureColumnSpec? Guidance { get; init; }
    public StructureColumnSpec? RequestedType { get; init; }
    public StructureColumnSpec? PreviousAnswer { get; init; }
    public StructureColumnSpec? PreviousAnswerHolding { get; init; }
    public StructureColumnSpec? PreviousAnswerEboe { get; init; }
    public StructureColumnSpec? Answer { get; init; }
    public StructureColumnSpec? AnswerHolding { get; init; }
    public StructureColumnSpec? AnswerEboe { get; init; }
    public StructureColumnSpec? RequestedExplanation { get; init; }
    public StructureColumnSpec? PreviousExplanation { get; init; }
    public StructureColumnSpec? CurrentExplanation { get; init; }
    public StructureColumnSpec? MaterialChange { get; init; }
    public StructureColumnSpec? HowExplanation { get; init; }
    public StructureColumnSpec? ProvidedBy { get; init; }
    public StructureColumnSpec? XrefId { get; init; }

    /// <summary>Every role with its declaration and whether the questionnaire variant and version have it.</summary>
    public IReadOnlyList<StructureRole> Roles(bool ed, string version) =>
    [
        new("questionNumber", QuestionNumber, true),
        new("text", Text, true),
        new("guidance", Guidance, true),
        new("requestedType", RequestedType, true),
        new("previousAnswer", PreviousAnswer, true),
        new("previousAnswerHolding", PreviousAnswerHolding, ed),
        new("previousAnswerEboe", PreviousAnswerEboe, ed),
        new("answer", Answer, true),
        new("answerHolding", AnswerHolding, ed),
        new("answerEboe", AnswerEboe, ed),
        new("requestedExplanation", RequestedExplanation, true),
        new("previousExplanation", PreviousExplanation, true),
        new("currentExplanation", CurrentExplanation, true),
        new("materialChange", MaterialChange, true),
        new("howExplanation", HowExplanation, version == "v02"),
        new("providedBy", ProvidedBy, true),
        new("xrefId", XrefId, true),
    ];
}

/// <summary>Loads an RLQ structure file strictly: unknown properties and roles are rejected, every error is collected.</summary>
public static class RlqStructureLoader
{
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static RlqStructure Load(string json, string? expectedVersion = null) =>
        Load(json, expectedVersion, RlqStructure.SupportedQuestionnaires);

    /// <summary>
    /// As <see cref="Load(string, string?)"/>, accepting only <paramref name="questionnaires"/> (e.g. just
    /// "rlq" for RLQ validation, which has no ED variant); another questionnaire is reported as such.
    /// </summary>
    /// <exception cref="ConfigException">The file is unparseable, null, invalid, or of another questionnaire.</exception>
    public static RlqStructure Load(string json, string? expectedVersion, IReadOnlyCollection<string> questionnaires)
    {
        StructureRules.Peek(json, questionnaires);
        return ConfigLoader.Load<RlqStructure>(json, s => s.Validate(expectedVersion));
    }
}
