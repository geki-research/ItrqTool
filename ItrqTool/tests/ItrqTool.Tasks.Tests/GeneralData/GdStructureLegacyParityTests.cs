using FluentAssertions;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralData;

/// <summary>
/// The production structure files configs/gd-v01.json and configs/gd-v02.json replace, for GD
/// validation, the legacy pair configs/gd-v0x-validation-config.json + schemas/gd-v0x.structure.json
/// (still read by GD inject). These tests pin that the new file states exactly the legacy facts: the
/// runtime config it maps to (with the legacy task settings supplied as parameters) equals the legacy
/// config, and the header schema it maps to equals the legacy schema, string for string. Together with
/// the unchanged GD exact-set suites this keeps every shipped GD finding byte-identical.
/// </summary>
public sealed class GdStructureLegacyParityTests
{
    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException(
            "Solution root (.slnx) not found above test output directory.");
    }

    private static GdStructure Structure(string version) =>
        GdStructureLoader.Load(File.ReadAllText(Path.Combine(SolutionRoot(), "configs", $"gd-{version}.json")), version);

    private static T LegacyConfig<T>(string version, Func<T, IReadOnlyList<string>> validate) =>
        ConfigLoader.Load(File.ReadAllText(Path.Combine(SolutionRoot(), "configs", $"gd-{version}-validation-config.json")), validate);

    private static WorksheetStructureSchema LegacySchema(string version) =>
        new WorksheetStructureSchemaLoader().Load(new WorksheetSchemaRef("gd", version), SolutionRoot());

    [Fact]
    public void V01_StructurePlusLegacySettings_EqualsLegacyConfig()
    {
        var legacy = LegacyConfig<GdV01Config>("v01", c => c.Validate());

        var mapped = Structure("v01").ToV01Config(legacy.DeviationThreshold, legacy.SeverityOverrides);

        mapped.Should().BeEquivalentTo(legacy, o => o.WithStrictOrdering());
    }

    [Fact]
    public void V02_StructurePlusLegacySettings_EqualsLegacyConfig()
    {
        var legacy = LegacyConfig<GdV02Config>("v02", c => c.ValidateForValidation());

        var mapped = Structure("v02").ToV02Config(
            legacy.DeviationThreshold, legacy.MaterialChangeExplanationTriggers, legacy.SeverityOverrides);

        mapped.Should().BeEquivalentTo(legacy, o => o.WithStrictOrdering());
    }

    [Theory]
    [InlineData("v01")]
    [InlineData("v02")]
    public void StructureHeaders_EqualLegacySchema_StringForString(string version)
    {
        var legacy = LegacySchema(version);

        var mapped = Structure(version).ToWorksheetSchema();

        mapped.Should().BeEquivalentTo(legacy, o => o.ComparingRecordsByMembers().WithStrictOrdering());
        mapped.Columns.Select(c => (c.Column, c.CanonicalHeader))
            .Should().Equal(legacy.Columns.Select(c => (c.Column, c.CanonicalHeader)));
    }
}
