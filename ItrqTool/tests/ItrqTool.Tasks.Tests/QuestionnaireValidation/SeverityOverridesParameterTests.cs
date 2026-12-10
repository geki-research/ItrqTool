using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation;

// The shared severityOverrides node parameter (GD and RLE validation). GD's message texts are pinned by
// GdValidationParametersTests; these cover the shared parser directly.
public sealed class SeverityOverridesParameterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Parse_AbsentOrBlank_IsNoOverrides(string? raw)
    {
        var errors = new List<string>();

        SeverityOverridesParameter.Parse(raw, errors).Should().BeEmpty();
        errors.Should().BeEmpty();
    }

    [Fact]
    public void Parse_Pairs_CaseInsensitiveSeverityNames()
    {
        var errors = new List<string>();

        var overrides = SeverityOverridesParameter.Parse("a=information; b = Warning", errors);

        errors.Should().BeEmpty();
        overrides.Should().BeEquivalentTo(new Dictionary<string, FindingEvaluation>
        {
            ["a"] = FindingEvaluation.Information,
            ["b"] = FindingEvaluation.Warning,
        });
    }

    [Fact]
    public void Parse_CollectsEveryProblem()
    {
        var errors = new List<string>();

        SeverityOverridesParameter.Parse("a=1; ; b; a=Error; a=Warning", errors);

        errors.Should().Equal(
            "severityOverrides entry 'a=1': '1' is not a severity (Information, Warning, Error, Fatal).",
            "severityOverrides contains an empty entry.",
            "severityOverrides entry 'b' is not of the form id=Severity.",
            "severityOverrides names 'a' more than once.");
    }
}
