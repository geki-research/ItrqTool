using ItrqTool.Tasks.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.ControlLevelQuestionValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Parsing;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Tasks.QuestionnaireStructure;

// ── ClqStructure — the structure definition of one CLQ ("IT Risk Control Self-Assessment") worksheet ──
//
// One file per version and reference year (configs/clq-v01.json, configs/clq-v02.json describe the 2025
// templates). Same format as the GD structure files, plus chapters (CLQ groups sections into chapters) and
// a per-column header row (the strengths / weaknesses headers sit in row 3). The text column holds the
// chapter and section names as well as the question text, whose "1.2)" prefix is the question number.
//
// Read by the identity check and by CLQ validation (ControlLevelQuestionValidation_v01/_v02 and the
// cross-version _v02_prev_v01/_v01_prev_v02), which maps a file plus the node's task settings to its runtime
// config: ToV01Config / ToV02Config. CLQ diff and inject still read their config + schema pairs; the files
// state the same letters, rows and headers
// (StructureFileLegacyParityTests).
public sealed class ClqStructure
{
    public string? Questionnaire { get; init; }
    public string? Version { get; init; }
    public int? FormatVersion { get; init; }
    public string? SheetName { get; init; }
    public int? HeaderRow { get; init; }
    public ClqStructureColumns? Columns { get; init; }
    public IReadOnlyList<StructureChapterSpec?>? Chapters { get; init; }
    public IReadOnlyList<StructureSectionSpec?>? Sections { get; init; }

    public const string QuestionnaireId = "clq";
    public static readonly IReadOnlyList<string> SupportedVersions = ["v01", "v02"];

    /// <summary>The worksheet-structure schema reference this file describes, e.g. ("clq","v02").</summary>
    public WorksheetSchemaRef SchemaRef => new(Questionnaire!, Version!);

    /// <summary>
    /// Structural rules. <paramref name="expectedVersion"/> pins the version; null accepts any supported one.
    /// </summary>
    public IReadOnlyList<string> Validate(string? expectedVersion = null)
    {
        var errors = new List<string>();
        StructureRules.ValidateHeaderFields(
            Questionnaire, [QuestionnaireId], Version, SupportedVersions, expectedVersion,
            FormatVersion, SheetName, HeaderRow, errors);
        if (errors.Count > 0)
            return errors;   // the role set depends on a valid version

        StructureRules.ValidateColumns(Columns?.Roles(Version!), $"CLQ {Version}", errors);
        StructureRules.ValidateBlocks(Chapters, chaptersAllowed: true, Sections, HeaderRow, errors);
        return errors;
    }

    /// <summary>The parse layout of a validated file: chapters and sections, names read from the text column.</summary>
    public QuestionnaireLayout ToLayout()
    {
        var text = Columns!.Text!.Column!.ToUpperInvariant();
        return new QuestionnaireLayout(
            QuestionTextColumn: text,
            Chapters: Chapters!.Select(c => new LayoutChapter(c!.Row!.Value, text)).ToList(),
            Sections: Sections!.Select(s => new LayoutSection(
                s!.HeaderRow!.Value, s.FirstDataRow!.Value, s.LastDataRow!.Value, text)).ToList());
    }

    /// <summary>Every declared chapter and section header with its expected name, in row order.</summary>
    public IReadOnlyList<StructureNameExpectation> NameExpectations() =>
        Chapters!.Select(c => new StructureNameExpectation(c!.Row!.Value, "chapter", c.ExpectedName!))
            .Concat(Sections!.Select(s => new StructureNameExpectation(s!.HeaderRow!.Value, "section", s.ExpectedName!)))
            .OrderBy(e => e.Row)
            .ToList();

    /// <summary>The header check of a validated file as the worksheet-structure gate consumes it.</summary>
    public WorksheetStructureSchema ToWorksheetSchema() =>
        StructureRules.ToWorksheetSchema(Questionnaire!, Version!, SheetName!, HeaderRow!.Value, Columns!.Roles(Version!));

    /// <summary>Maps a validated v01 file plus the node's task settings to the CLQ v01 runtime config.</summary>
    public ClqV01Config ToV01Config(ClqValidationTaskSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var c = Columns!;
        return new ClqV01Config
        {
            TextColumn                = c.Text!.Column!,
            GuidanceColumn            = c.Guidance!.Column!,
            PreviousAnswerColumn      = c.PreviousAnswer!.Column!,
            PreviousExplanationColumn = c.PreviousExplanation!.Column!,
            AnswerColumn              = c.Answer!.Column!,
            StrengthsColumn           = c.Strengths!.Column!,
            WeaknessesColumn          = c.Weaknesses!.Column!,
            ProvidedByColumn          = c.ProvidedBy!.Column!,
            XrefIdColumn              = c.XrefId!.Column!,
            SheetName                 = SheetName!,
            ChapterRows               = ChapterRows(),
            SectionRows               = SectionRows(),
            AllowedAnswers            = settings.AllowedAnswers,
            DeviationThreshold        = settings.DeviationThreshold,
            CheckLastYearsAnswerColumn = settings.CheckLastYearsAnswerColumn,
            SeverityOverrides         = settings.SeverityOverrides,
        };
    }

    /// <summary>Maps a validated v02 file plus the node's task settings to the CLQ v02 runtime config.</summary>
    public ControlLevelQuestionValidationV02Config ToV02Config(ClqValidationTaskSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var c = Columns!;
        return new ControlLevelQuestionValidationV02Config
        {
            TextColumn                = c.Text!.Column!,
            GuidanceColumn            = c.Guidance!.Column!,
            PreviousAnswerColumn      = c.PreviousAnswer!.Column!,
            PreviousExplanationColumn = c.PreviousExplanation!.Column!,
            AnswerColumn              = c.Answer!.Column!,
            StrengthsColumn           = c.Strengths!.Column!,
            WeaknessesColumn          = c.Weaknesses!.Column!,
            AnswerStabilityColumn     = c.AnswerStability!.Column!,
            ProvidedByColumn          = c.ProvidedBy!.Column!,
            XrefIdColumn              = c.XrefId!.Column!,
            SheetName                 = SheetName!,
            ChapterRows               = ChapterRows(),
            SectionRows               = SectionRows(),
            AllowedAnswers            = settings.AllowedAnswers,
            AllowedStabilityAnswers   = settings.AllowedStabilityAnswers,
            DeviationThreshold        = settings.DeviationThreshold,
            CheckLastYearsAnswerColumn = settings.CheckLastYearsAnswerColumn,
            SeverityOverrides         = settings.SeverityOverrides,
        };
    }

    // The chapter rows and "<header>:<first>-<last>" section strings of the legacy configs, in file order.
    private IReadOnlyList<string> ChapterRows() =>
        Chapters!.Select(ch => ch!.Row!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList();

    private IReadOnlyList<string> SectionRows() =>
        Sections!.Select(s => $"{s!.HeaderRow}:{s.FirstDataRow}-{s.LastDataRow}").ToList();
}

/// <summary>
/// The role → column declarations of a CLQ structure file. One property per role, so strict loading rejects
/// an unknown role; <see cref="AnswerStability"/> exists in v02 only.
/// </summary>
public sealed class ClqStructureColumns
{
    public StructureColumnSpec? Text { get; init; }
    public StructureColumnSpec? Guidance { get; init; }
    public StructureColumnSpec? PreviousAnswer { get; init; }
    public StructureColumnSpec? PreviousExplanation { get; init; }
    public StructureColumnSpec? Answer { get; init; }
    public StructureColumnSpec? Strengths { get; init; }
    public StructureColumnSpec? Weaknesses { get; init; }
    public StructureColumnSpec? AnswerStability { get; init; }
    public StructureColumnSpec? ProvidedBy { get; init; }
    public StructureColumnSpec? XrefId { get; init; }

    /// <summary>Every role with its declaration and whether <paramref name="version"/> has it.</summary>
    public IReadOnlyList<StructureRole> Roles(string version) =>
    [
        new("text", Text, true),
        new("guidance", Guidance, true),
        new("previousAnswer", PreviousAnswer, true),
        new("previousExplanation", PreviousExplanation, true),
        new("answer", Answer, true),
        new("strengths", Strengths, true),
        new("weaknesses", Weaknesses, true),
        new("answerStability", AnswerStability, version == "v02"),
        new("providedBy", ProvidedBy, true),
        new("xrefId", XrefId, true),
    ];
}

/// <summary>Loads a CLQ structure file strictly: unknown properties and roles are rejected, every error is collected.</summary>
public static class ClqStructureLoader
{
    /// <exception cref="ConfigException">The file is unparseable, null, or invalid.</exception>
    public static ClqStructure Load(string json, string? expectedVersion = null)
    {
        StructureRules.Peek(json, [ClqStructure.QuestionnaireId]);
        return ConfigLoader.Load<ClqStructure>(json, s => s.Validate(expectedVersion));
    }
}
