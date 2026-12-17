using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation;

public sealed class ValidationTaskSettingsTests
{
    private static Dictionary<string, string> Params(params (string Key, string Value)[] entries)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in entries) d[k] = v;
        return d;
    }

    private static IReadOnlyList<string> Errors(Dictionary<string, string> p, bool withTriggers) =>
        ValidationTaskSettings.TryParse(p, withTriggers, out _);

    [Fact]
    public void V02Settings_AreParsed()
    {
        var errors = ValidationTaskSettings.TryParse(Params(
                ("deviationThreshold", " 0.25 "),
                ("materialChangeExplanationTriggers", "Yes; Partly"),
                ("severityOverrides", "cross-year.answer-deviation=information; input-cell.answer.missing=Warning")),
            withTriggers: true, out var result);

        errors.Should().BeEmpty();
        result!.DeviationThreshold.Should().Be(0.25);
        result.MaterialChangeExplanationTriggers.Should().Equal("Yes", "Partly");
        result.SeverityOverrides.Should().BeEquivalentTo(new Dictionary<string, FindingEvaluation>
        {
            ["cross-year.answer-deviation"] = FindingEvaluation.Information,
            ["input-cell.answer.missing"]   = FindingEvaluation.Warning,
        });
    }

    [Fact]
    public void V01Settings_WithoutOverrides_AreParsed()
    {
        var errors = ValidationTaskSettings.TryParse(Params(("deviationThreshold", "0")), withTriggers: false, out var result);

        errors.Should().BeEmpty();
        result!.DeviationThreshold.Should().Be(0);
        result.MaterialChangeExplanationTriggers.Should().BeEmpty();
        result.SeverityOverrides.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null,   "deviationThreshold is required.")]
    [InlineData(" ",    "deviationThreshold is required.")]
    [InlineData("abc",  "deviationThreshold 'abc' is not a number (use a decimal point, e.g. 0.25).")]
    [InlineData("0,25", "deviationThreshold '0,25' is not a number (use a decimal point, e.g. 0.25).")]
    [InlineData("NaN",  "deviationThreshold 'NaN' is not a number (use a decimal point, e.g. 0.25).")]
    [InlineData("-0.1", "deviationThreshold must be >= 0 (found -0.1).")]
    public void BadThreshold_IsReported(string? value, string expected)
    {
        var p = value is null ? Params() : Params(("deviationThreshold", value));

        Errors(p, withTriggers: false).Should().ContainSingle().Which.Should().Be(expected);
    }

    [Theory]
    [InlineData(null,   0d)]
    [InlineData(" ",    0d)]
    [InlineData("10",   10d)]
    [InlineData(" 0.5 ", 0.5d)]
    [InlineData("0",    0d)]
    public void DeviationMinimumValue_IsParsed_AbsentIsZero(string? value, double expected)
    {
        var p = Params(("deviationThreshold", "0.25"));
        if (value is not null) p["deviationMinimumValue"] = value;

        ValidationTaskSettings.TryParse(p, withTriggers: false, out var result).Should().BeEmpty();
        result!.DeviationMinimumValue.Should().Be(expected);
    }

    [Theory]
    [InlineData("abc", "deviationMinimumValue 'abc' is not a number (use a decimal point, e.g. 10 or 0.5).")]
    [InlineData("1,5", "deviationMinimumValue '1,5' is not a number (use a decimal point, e.g. 10 or 0.5).")]
    [InlineData("Infinity", "deviationMinimumValue 'Infinity' is not a number (use a decimal point, e.g. 10 or 0.5).")]
    [InlineData("-1",  "deviationMinimumValue must be >= 0 (found -1).")]
    public void BadDeviationMinimumValue_IsReported(string value, string expected)
    {
        var p = Params(("deviationThreshold", "0.25"), ("deviationMinimumValue", value));

        Errors(p, withTriggers: false).Should().ContainSingle().Which.Should().Be(expected);
    }

    [Fact]
    public void BadDeviationMinimumValue_IsReportedWithTheOtherProblems()
    {
        var p = Params(("deviationMinimumValue", "-1"));

        Errors(p, withTriggers: true).Should().BeEquivalentTo(
            "deviationThreshold is required.",
            "deviationMinimumValue must be >= 0 (found -1).",
            "materialChangeExplanationTriggers is required.");
    }

    [Theory]
    [InlineData(null,      true,  "materialChangeExplanationTriggers is required.")]
    [InlineData("",        true,  "materialChangeExplanationTriggers is required.")]
    [InlineData("Yes;;No", true,  "materialChangeExplanationTriggers 'Yes;;No' contains an empty entry.")]
    [InlineData("Yes",     false, "materialChangeExplanationTriggers is not used by this task; remove it.")]
    public void BadTriggers_AreReported(string? value, bool withTriggers, string expected)
    {
        var p = Params(("deviationThreshold", "0.25"));
        if (value is not null) p["materialChangeExplanationTriggers"] = value;

        Errors(p, withTriggers).Should().ContainSingle().Which.Should().Be(expected);
    }

    [Theory]
    [InlineData("a=Warning;",            "severityOverrides contains an empty entry.")]
    [InlineData("a.b",                   "severityOverrides entry 'a.b' is not of the form id=Severity.")]
    [InlineData("=Warning",              "severityOverrides entry '=Warning' is not of the form id=Severity.")]
    [InlineData("a=Warning=Error",       "severityOverrides entry 'a=Warning=Error' is not of the form id=Severity.")]
    [InlineData("a=Severe",              "severityOverrides entry 'a=Severe': 'Severe' is not a severity (Information, Warning, Error, Fatal).")]
    [InlineData("a=2",                   "severityOverrides entry 'a=2': '2' is not a severity (Information, Warning, Error, Fatal).")]
    [InlineData("a=Warning;a=Error",     "severityOverrides names 'a' more than once.")]
    public void BadOverrides_AreReported(string value, string expected)
    {
        var p = Params(("deviationThreshold", "0.25"), ("severityOverrides", value));

        Errors(p, withTriggers: false).Should().ContainSingle().Which.Should().Be(expected);
    }

    [Fact]
    public void EveryProblem_IsReported_AndNoResultIsReturned()
    {
        var errors = ValidationTaskSettings.TryParse(
            Params(("severityOverrides", "x")), withTriggers: true, out var result);

        result.Should().BeNull();
        errors.Should().HaveCount(3);
    }
}
