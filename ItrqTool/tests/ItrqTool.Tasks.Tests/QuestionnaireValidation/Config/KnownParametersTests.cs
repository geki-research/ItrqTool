using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Config;

/// <summary>A parameter name the task does not know stops it, naming the parameter (user decision 2026-12-28).</summary>
public sealed class KnownParametersTests
{
    private static readonly Dictionary<string, string> Clq = new()
    {
        ["allowedAnswers"] = "1;2", ["deviationThreshold"] = "2", ["checkLastYearsAnswerColumn"] = "true",
    };

    [Fact]
    public void AddUnknown_NamesEveryUnknownParameterAndTheKnownOnes()
    {
        var errors = new List<string>();
        KnownParameters.AddUnknown(
            new Dictionary<string, string> { ["b"] = "", ["x"] = "", ["a"] = "", ["A"] = "" }, ["a", "c"], errors, "b");

        errors.Should().Equal(
            "'A' is not a parameter of this task (known: a, c).",
            "'x' is not a parameter of this task (known: a, c).");
    }

    [Theory]
    [InlineData("consistencyRuleFullFilename")]
    [InlineData("severityOverride")]
    [InlineData("DeviationMinimumValue")]
    public void GdRlqSettings_MisspeltName_IsAnError(string name)
    {
        ValidationTaskSettings.TryParse(
                new Dictionary<string, string> { ["deviationThreshold"] = "0.25", [name] = "1" }, withTriggers: false, out var settings)
            .Should().ContainSingle().Which.Should().StartWith($"'{name}' is not a parameter of this task");
        settings.Should().BeNull();
    }

    [Theory]
    [InlineData("allowedEmptyAnswerFullFilename")]
    [InlineData("consistencyRulesFullFilename")]   // GD and RLQ only
    public void ClqSettings_UnknownName_IsAnError(string name)
    {
        ClqValidationTaskSettings.TryParse(new Dictionary<string, string>(Clq) { [name] = "x" }, withStability: false, out _)
            .Should().ContainSingle().Which.Should().StartWith($"'{name}' is not a parameter of this task");
    }

    [Fact]
    public void Settings_EveryDocumentedName_IsAccepted()
    {
        ValidationTaskSettings.TryParse(new Dictionary<string, string>
        {
            ["currentStructureFullFilename"] = "a", ["previousStructureFullFilename"] = "b", ["deviationThreshold"] = "0.25",
            ["deviationMinimumValue"] = "10", ["materialChangeExplanationTriggers"] = "Yes",
            ["allowedEmptyAnswersFullFilename"] = "c", ["consistencyRulesFullFilename"] = "d",
            ["severityOverrides"] = "", ["requestedDataNotApplicable"] = "-",
        }, withTriggers: true, out _).Should().BeEmpty();
        ClqValidationTaskSettings.TryParse(new Dictionary<string, string>(Clq)
        {
            ["currentStructureFullFilename"] = "a", ["previousStructureFullFilename"] = "b", ["allowedStabilityAnswers"] = "Yes;No",
            ["allowedEmptyAnswersFullFilename"] = "c", ["severityOverrides"] = "", ["requestedDataNotApplicable"] = "-",
        }, withStability: true, out _).Should().BeEmpty();
    }

    // Every validation and identity-check task, found by type: a new one cannot forget the check.
    public static TheoryData<string> CheckedTasks()
    {
        var data = new TheoryData<string>();
        foreach (var t in TaskTypes()) data.Add(t.Name);
        return data;
    }

    private static IEnumerable<Type> TaskTypes() =>
        typeof(KnownParameters).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IWorkflowTask).IsAssignableFrom(t)
                        && (t.Name.Contains("ValidationV0") || t.Name.EndsWith("IdentityCheckTask")))
            .OrderBy(t => t.Name, StringComparer.Ordinal);

    [Fact]
    public void CheckedTasks_AreAllThirteenValidationsAndThreeIdentityChecks() => TaskTypes().Should().HaveCount(16);

    [Theory]
    [MemberData(nameof(CheckedTasks))]
    public async Task Task_UnknownParameter_FailsNamingIt(string typeName)
    {
        var type = TaskTypes().Single(t => t.Name == typeName);
        var ctor = type.GetConstructors().Single();
        var task = (IWorkflowTask)ctor.Invoke(ctor.GetParameters().Select(p => Argument(p.ParameterType)).ToArray());

        var result = await task.ExecuteAsync(new TaskExecutionContext(
            "t", new Dictionary<string, string>(), new Dictionary<string, string> { ["report"] = "r" }, NullLogger.Instance, ".")
        {
            Parameters = new Dictionary<string, string>
            {
                ["structureFullFilename"] = "a", ["currentStructureFullFilename"] = "a", ["previousStructureFullFilename"] = "b",
                ["severityOveride"] = "x",
            },
        }, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle()
            .Which.Text.Should().Contain("'severityOveride' is not a parameter of this task");
    }

    private static object Argument(Type t) =>
        t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IEnumerable<>)
            ? Array.CreateInstance(t.GetGenericArguments()[0], 0)
            : Substitute.For([t], []);
}
