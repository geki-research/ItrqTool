using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation;

public sealed class ClqValidationTaskSettingsTests
{
    private static Dictionary<string, string> Params(params (string Key, string Value)[] entries)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in entries) d[k] = v;
        return d;
    }

    // The settings that parse; a test removes or replaces one entry.
    private static Dictionary<string, string> Valid(bool withStability)
    {
        var p = Params(("allowedAnswers", "1;2;3;4"), ("deviationThreshold", "2"), ("checkLastYearsAnswerColumn", "true"));
        if (withStability) p["allowedStabilityAnswers"] = "Yes;No";
        return p;
    }

    private static IReadOnlyList<string> Errors(Dictionary<string, string> p, bool withStability) =>
        ClqValidationTaskSettings.TryParse(p, withStability, out _);

    [Fact]
    public void V02Settings_AreParsed()
    {
        var errors = ClqValidationTaskSettings.TryParse(Params(
                ("allowedAnswers", " 1; 2 ;3;4 "),
                ("allowedStabilityAnswers", "Yes; No"),
                ("deviationThreshold", " 2 "),
                ("checkLastYearsAnswerColumn", " True "),
                ("severityOverrides", "cross-year.answer-deviation=Warning")),
            withStability: true, out var result);

        errors.Should().BeEmpty();
        result!.AllowedAnswers.Should().Equal("1", "2", "3", "4");
        result.AllowedStabilityAnswers.Should().Equal("Yes", "No");
        result.DeviationThreshold.Should().Be(2);
        result.CheckLastYearsAnswerColumn.Should().BeTrue();
        result.SeverityOverrides.Should().BeEquivalentTo(new Dictionary<string, FindingEvaluation>
        {
            ["cross-year.answer-deviation"] = FindingEvaluation.Warning,
        });
    }

    [Fact]
    public void V01Settings_WithoutOverrides_AreParsed()
    {
        var errors = ClqValidationTaskSettings.TryParse(Valid(withStability: false), withStability: false, out var result);

        errors.Should().BeEmpty();
        result!.AllowedAnswers.Should().Equal("1", "2", "3", "4");
        result.AllowedStabilityAnswers.Should().BeEmpty();
        result.DeviationThreshold.Should().Be(2);
        result.CheckLastYearsAnswerColumn.Should().BeTrue();
        result.SeverityOverrides.Should().BeEmpty();
    }

    // The order is kept: the answer-not-in-allowed-set message lists the answers as configured.
    [Fact]
    public void AllowedAnswers_KeepTheirOrder()
    {
        var p = Valid(withStability: false);
        p["allowedAnswers"] = "4;3;N/A;1";

        ClqValidationTaskSettings.TryParse(p, withStability: false, out var result).Should().BeEmpty();

        result!.AllowedAnswers.Should().Equal("4", "3", "N/A", "1");
    }

    [Theory]
    [InlineData("allowedAnswers", null,      "allowedAnswers is required.")]
    [InlineData("allowedAnswers", " ",       "allowedAnswers is required.")]
    [InlineData("allowedAnswers", "1;;2",    "allowedAnswers '1;;2' contains an empty entry.")]
    [InlineData("allowedAnswers", "1;2;",    "allowedAnswers '1;2;' contains an empty entry.")]
    [InlineData("allowedStabilityAnswers", null,   "allowedStabilityAnswers is required.")]
    [InlineData("allowedStabilityAnswers", "Yes;", "allowedStabilityAnswers 'Yes;' contains an empty entry.")]
    public void BadList_IsReported(string key, string? value, string expected)
    {
        var p = Valid(withStability: true);
        if (value is null) p.Remove(key); else p[key] = value;

        Errors(p, withStability: true).Should().Equal(expected);
    }

    [Theory]
    [InlineData(null,  "deviationThreshold is required.")]
    [InlineData(" ",   "deviationThreshold is required.")]
    [InlineData("abc", "deviationThreshold 'abc' is not a whole number (e.g. 2).")]
    [InlineData("2.5", "deviationThreshold '2.5' is not a whole number (e.g. 2).")]
    [InlineData("0.25","deviationThreshold '0.25' is not a whole number (e.g. 2).")]
    [InlineData("0",   "deviationThreshold must be greater than 0 (found 0).")]
    [InlineData("-1",  "deviationThreshold must be greater than 0 (found -1).")]
    public void BadThreshold_IsReported(string? value, string expected)
    {
        var p = Valid(withStability: false);
        if (value is null) p.Remove("deviationThreshold"); else p["deviationThreshold"] = value;

        Errors(p, withStability: false).Should().Equal(expected);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("FALSE", false)]
    public void CheckLastYearsAnswerColumn_IsParsed(string value, bool expected)
    {
        var p = Valid(withStability: false);
        p["checkLastYearsAnswerColumn"] = value;

        ClqValidationTaskSettings.TryParse(p, withStability: false, out var result).Should().BeEmpty();

        result!.CheckLastYearsAnswerColumn.Should().Be(expected);
    }

    [Theory]
    [InlineData(null,  "checkLastYearsAnswerColumn is required (true or false).")]
    [InlineData(" ",   "checkLastYearsAnswerColumn is required (true or false).")]
    [InlineData("yes", "checkLastYearsAnswerColumn 'yes' is not true or false.")]
    [InlineData("0",   "checkLastYearsAnswerColumn '0' is not true or false.")]
    public void BadCheckLastYearsAnswerColumn_IsReported(string? value, string expected)
    {
        var p = Valid(withStability: false);
        if (value is null) p.Remove("checkLastYearsAnswerColumn"); else p["checkLastYearsAnswerColumn"] = value;

        Errors(p, withStability: false).Should().Equal(expected);
    }

    [Fact]
    public void V01_StabilityAnswers_AreRejected()
    {
        var p = Valid(withStability: false);
        p["allowedStabilityAnswers"] = "Yes;No";

        Errors(p, withStability: false).Should().Equal("allowedStabilityAnswers is not used by this task; remove it.");
    }

    // The GD/RLQ settings have no meaning for CLQ: present (even blank) → rejected.
    [Theory]
    [InlineData("materialChangeExplanationTriggers", "Yes")]
    [InlineData("deviationMinimumValue", "10")]
    [InlineData("deviationMinimumValue", "")]
    public void GdRlqSettings_AreRejected(string key, string value)
    {
        var p = Valid(withStability: true);
        p[key] = value;

        Errors(p, withStability: true).Should().Equal($"{key} is not used by this task; remove it.");
    }

    [Fact]
    public void BadSeverityOverrides_AreReported()
    {
        var p = Valid(withStability: false);
        p["severityOverrides"] = "cross-year.answer-deviation=Loud";

        Errors(p, withStability: false).Should().ContainSingle().Which.Should()
            .StartWith("severityOverrides entry 'cross-year.answer-deviation=Loud': 'Loud' is not a severity");
    }

    [Fact]
    public void EveryProblem_IsReported_InParameterOrder()
    {
        var p = Params(
            ("allowedStabilityAnswers", "Yes;No"),
            ("materialChangeExplanationTriggers", "Yes"),
            ("deviationMinimumValue", "10"));

        Errors(p, withStability: false).Should().Equal(
            "allowedAnswers is required.",
            "allowedStabilityAnswers is not used by this task; remove it.",
            "deviationThreshold is required.",
            "checkLastYearsAnswerColumn is required (true or false).",
            "materialChangeExplanationTriggers is not used by this task; remove it.",
            "deviationMinimumValue is not used by this task; remove it.");
    }

    [Fact]
    public void NullParameters_Throw()
    {
        var act = () => ClqValidationTaskSettings.TryParse(null!, withStability: false, out _);
        act.Should().Throw<ArgumentNullException>();
    }
}
