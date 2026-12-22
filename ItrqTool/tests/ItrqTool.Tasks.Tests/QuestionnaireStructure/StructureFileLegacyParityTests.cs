using FluentAssertions;
using ItrqTool.Tasks.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.ControlLevelQuestionValidationV02;
using ItrqTool.Tasks.QuestionnaireStructure;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.RiskLevelQuestionValidationV01;
using ItrqTool.Tasks.RiskLevelQuestionValidationV02;
using ItrqTool.Tasks.WorksheetStructure;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireStructure;

/// <summary>
/// The CLQ and RLQ structure files (configs/clq-v0x.json, rlq-v0x.json, rlq-ed-v0x.json) state the same
/// worksheet facts as the legacy config + schema pairs that CLQ/RLQ inject (and CLQ/RLQ validation before
/// they moved to the structure files) read: the same letters, sheet, section and chapter rows, and the same
/// headers, string for string. Chapter and section names are new facts the legacy pairs never stated.
/// </summary>
public sealed class StructureFileLegacyParityTests
{
    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    private static string Config(string name) => File.ReadAllText(Path.Combine(SolutionRoot(), "configs", name));

    private static WorksheetStructureSchema LegacySchema(string questionnaire, string version) =>
        new WorksheetStructureSchemaLoader().Load(new WorksheetSchemaRef(questionnaire, version), SolutionRoot());

    private static void HeadersEqual(WorksheetStructureSchema mapped, WorksheetStructureSchema legacy)
    {
        mapped.Should().BeEquivalentTo(legacy, o => o.ComparingRecordsByMembers().WithStrictOrdering());
        mapped.Columns.Select(c => (c.Column, c.Row, c.CanonicalHeader))
            .Should().Equal(legacy.Columns.Select(c => (c.Column, c.Row, c.CanonicalHeader)));
    }

    // ── CLQ ──

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void Clq_Headers_EqualLegacySchema(string version)
    {
        var structure = ClqStructureLoader.Load(Config($"clq-{version}.json"), version);

        HeadersEqual(structure.ToWorksheetSchema(), LegacySchema("clq", version));
    }

    [Fact]
    public void ClqV01_LettersAndLayout_EqualLegacyConfig()
    {
        var legacy = ConfigLoader.Load<ClqV01Config>(Config("clq-v01-validation-config.json"), c => c.Validate());
        var structure = ClqStructureLoader.Load(Config("clq-v01.json"), "v01");
        var c = structure.Columns!;

        structure.SheetName.Should().Be(legacy.SheetName);
        new[] { c.Text, c.Guidance, c.PreviousAnswer, c.PreviousExplanation, c.Answer, c.Strengths, c.Weaknesses, c.ProvidedBy, c.XrefId }
            .Select(s => s!.Column).Should().Equal(
                legacy.TextColumn, legacy.GuidanceColumn, legacy.PreviousAnswerColumn, legacy.PreviousExplanationColumn,
                legacy.AnswerColumn, legacy.StrengthsColumn, legacy.WeaknessesColumn, legacy.ProvidedByColumn, legacy.XrefIdColumn);
        structure.ToLayout().Should().BeEquivalentTo(
            LayoutParser.Parse(legacy.ChapterRows, legacy.SectionRows, legacy.TextColumn, legacy.TextColumn, legacy.TextColumn),
            o => o.WithStrictOrdering());
    }

    [Fact]
    public void ClqV02_LettersAndLayout_EqualLegacyConfig()
    {
        var legacy = ConfigLoader.Load<ControlLevelQuestionValidationV02Config>(
            Config("clq-v02-validation-config.json"), c => c.Validate());
        var structure = ClqStructureLoader.Load(Config("clq-v02.json"), "v02");
        var c = structure.Columns!;

        structure.SheetName.Should().Be(legacy.SheetName);
        new[] { c.Text, c.Guidance, c.PreviousAnswer, c.PreviousExplanation, c.Answer, c.Strengths, c.Weaknesses,
                c.AnswerStability, c.ProvidedBy, c.XrefId }
            .Select(s => s!.Column).Should().Equal(
                legacy.TextColumn, legacy.GuidanceColumn, legacy.PreviousAnswerColumn, legacy.PreviousExplanationColumn,
                legacy.AnswerColumn, legacy.StrengthsColumn, legacy.WeaknessesColumn, legacy.AnswerStabilityColumn,
                legacy.ProvidedByColumn, legacy.XrefIdColumn);
        structure.ToLayout().Should().BeEquivalentTo(
            LayoutParser.Parse(legacy.ChapterRows, legacy.SectionRows, legacy.TextColumn, legacy.TextColumn, legacy.TextColumn),
            o => o.WithStrictOrdering());
    }

    // CLQ validation reads the structure file plus the node's settings: with the legacy settings that is the
    // legacy config, field for field (so the shipped findings are unchanged).
    [Fact]
    public void ClqV01_PlusLegacySettings_EqualsLegacyConfig()
    {
        var legacy = ConfigLoader.Load<ClqV01Config>(Config("clq-v01-validation-config.json"), c => c.Validate());

        var mapped = ClqStructureLoader.Load(Config("clq-v01.json"), "v01").ToV01Config(
            new ClqValidationTaskSettings(
                legacy.AllowedAnswers, [], legacy.DeviationThreshold, CheckLastYearsAnswerColumn: true, legacy.SeverityOverrides));

        mapped.Should().BeEquivalentTo(legacy, o => o.WithStrictOrdering());
        mapped.Validate().Should().BeEmpty();
    }

    [Fact]
    public void ClqV02_PlusLegacySettings_EqualsLegacyConfig()
    {
        var legacy = ConfigLoader.Load<ControlLevelQuestionValidationV02Config>(
            Config("clq-v02-validation-config.json"), c => c.Validate());

        var mapped = ClqStructureLoader.Load(Config("clq-v02.json"), "v02").ToV02Config(
            new ClqValidationTaskSettings(
                legacy.AllowedAnswers, legacy.AllowedStabilityAnswers, legacy.DeviationThreshold,
                CheckLastYearsAnswerColumn: true, legacy.SeverityOverrides));

        mapped.Should().BeEquivalentTo(legacy, o => o.WithStrictOrdering());
        mapped.Validate().Should().BeEmpty();
    }

    // The trial workflows carry the legacy settings as node parameters: parsed, they are the legacy settings.
    [Theory]
    [InlineData("v01", "clq-v01-validation-config.json")]
    [InlineData("v02", "clq-v02-validation-config.json")]
    public void ClqTrialWorkflowSettings_EqualLegacySettings(string version, string legacyFile)
    {
        var workflow = System.Text.Json.JsonDocument.Parse(
            File.ReadAllText(Path.Combine(SolutionRoot(), "workflows", $"clq-{version}-validation-trial.json")));
        var node = workflow.RootElement.GetProperty("tasks").EnumerateArray()
            .Single(t => t.GetProperty("type").GetString() == $"ControlLevelQuestionValidation_{version}");
        var parameters = node.GetProperty("parameters").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.OrdinalIgnoreCase);

        ClqValidationTaskSettings.TryParse(parameters, withStability: version == "v02", out var settings)
            .Should().BeEmpty();
        parameters["currentStructureFullFilename"].Should().Be($"configs/clq-{version}.json");
        parameters["previousStructureFullFilename"].Should().Be($"configs/clq-{version}.json");

        if (version == "v01")
        {
            var legacy = ConfigLoader.Load<ClqV01Config>(Config(legacyFile), c => c.Validate());
            settings!.AllowedAnswers.Should().Equal(legacy.AllowedAnswers);
            settings.DeviationThreshold.Should().Be(legacy.DeviationThreshold);
            settings.SeverityOverrides.Should().BeEquivalentTo(legacy.SeverityOverrides);
        }
        else
        {
            var legacy = ConfigLoader.Load<ControlLevelQuestionValidationV02Config>(Config(legacyFile), c => c.Validate());
            settings!.AllowedAnswers.Should().Equal(legacy.AllowedAnswers);
            settings.AllowedStabilityAnswers.Should().Equal(legacy.AllowedStabilityAnswers);
            settings.DeviationThreshold.Should().Be(legacy.DeviationThreshold);
            settings.SeverityOverrides.Should().BeEquivalentTo(legacy.SeverityOverrides);
        }
    }

    // ── RLQ and RLQ-ED ──

    [Theory]
    [InlineData("rlq", "v01")]
    [InlineData("rlq", "v02")]
    [InlineData("rlq-ed", "v01")]
    [InlineData("rlq-ed", "v02")]
    public void Rlq_Headers_EqualLegacySchema(string questionnaire, string version)
    {
        var structure = RlqStructureLoader.Load(Config($"{questionnaire}-{version}.json"), version);

        structure.Questionnaire.Should().Be(questionnaire);
        HeadersEqual(structure.ToWorksheetSchema(), LegacySchema(questionnaire, version));
    }

    [Theory]
    [InlineData("rlq-v01.json", "rlq-v01-validation-config.json")]
    [InlineData("rlq-ed-v01.json", "rlq-ed-v01-columns-config.json")]
    public void RlqV01_PlusLegacySettings_EqualsLegacyConfig(string structureFile, string legacyFile)
    {
        var legacy = ConfigLoader.Load<RlqV01Config>(Config(legacyFile), c => c.Validate());

        var mapped = RlqStructureLoader.Load(Config(structureFile), "v01")
            .ToV01Config(legacy.DeviationThreshold, legacy.SeverityOverrides);

        mapped.Should().BeEquivalentTo(legacy, o => o.WithStrictOrdering());
    }

    [Theory]
    [InlineData("rlq-v02.json", "rlq-v02-validation-config.json")]
    [InlineData("rlq-ed-v02.json", "rlq-ed-v02-columns-config.json")]
    public void RlqV02_PlusLegacySettings_EqualsLegacyConfig(string structureFile, string legacyFile)
    {
        var legacy = ConfigLoader.Load<RlqV02Config>(Config(legacyFile), c => c.Validate());

        var mapped = RlqStructureLoader.Load(Config(structureFile), "v02")
            .ToV02Config(legacy.DeviationThreshold, legacy.MaterialChangeExplanationTriggers, legacy.SeverityOverrides);

        mapped.Should().BeEquivalentTo(legacy, o => o.WithStrictOrdering());
    }
}
