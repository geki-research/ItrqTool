using System.Text.Json.Nodes;
using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.WorksheetStructure;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Config;

public sealed class ConsistencyRuleListTests
{
    private static readonly WorksheetSchemaRef RlqV02 = new("rlq", "v02");

    private static JsonObject File(string rules, string questionnaire = "rlq", string version = "v02") => new()
    {
        ["questionnaire"] = questionnaire,
        ["version"] = version,
        ["comment"] = "for the maintainer",
        ["rules"] = JsonNode.Parse(rules),
    };

    private static ConsistencyRuleList Load(string rules) => ConsistencyRuleList.Load(File(rules).ToJsonString(), RlqV02);

    [Fact]
    public void FullRule_IsLoaded()
    {
        var rule = Load("""
            [ { "left": "[R-1]", "relation": ">=", "right": "[R-1a] + [R-1b]", "tolerance": 0.5,
                "severity": "warning", "reason": " part of 1 ", "comment": "H1 / H2" } ]
            """).Rules.Single();

        rule.Left.ToString().Should().Be("[R-1]");
        rule.Relation.Should().Be(ConsistencyRelation.GreaterOrEqual);
        rule.Right.ToString().Should().Be("[R-1a] + [R-1b]");
        rule.Tolerance.Should().Be(0.5);
        rule.Severity.Should().Be(FindingEvaluation.Warning);
        rule.Reason.Should().Be("part of 1");
        rule.AnswerIds.Should().Equal("R-1", "R-1a", "R-1b");
    }

    [Fact]
    public void OptionalFields_HaveDefaults()
    {
        var rule = Load("""[ { "left": "[R-1]", "relation": "=", "right": "[R-2]" } ]""").Rules.Single();

        rule.Tolerance.Should().Be(0.005);
        rule.Severity.Should().BeNull("the finding's usual severity applies");
        rule.Reason.Should().BeNull();
    }

    [Theory]
    [InlineData(">=", ConsistencyRelation.GreaterOrEqual)]
    [InlineData("<=", ConsistencyRelation.LessOrEqual)]
    [InlineData("=", ConsistencyRelation.Equal)]
    [InlineData("!=", ConsistencyRelation.NotEqual)]
    [InlineData("bothZeroOrNeither", ConsistencyRelation.BothZeroOrNeither)]
    public void EveryRelation_IsRead(string text, ConsistencyRelation expected) =>
        Load($$"""[ { "left": "[R-1]", "relation": "{{text}}", "right": "[R-2]" } ]""")
            .Rules.Single().Relation.Should().Be(expected);

    [Fact]
    public void NoRules_IsValid() => Load("[]").Rules.Should().BeEmpty();

    [Theory]
    [InlineData("""[ null ]""", "rules[0] must not be null.")]
    [InlineData("""[ { "relation": "=", "right": "[R-2]" } ]""", "rules[0].left must not be empty.")]
    [InlineData("""[ { "left": "[R-1] +", "relation": "=", "right": "[R-2]" } ]""",
        "rules[0].left '[R-1] +': an answer id or a number is missing at the end (position 8).")]
    [InlineData("""[ { "left": "[R-1]", "relation": "=", "right": "R-2" } ]""", "rules[0].right 'R-2': unexpected 'R'")]
    [InlineData("""[ { "left": "[R-1]", "relation": ">", "right": "[R-2]" } ]""",
        "rules[0].relation must be one of >=, <=, =, !=, bothZeroOrNeither (found '>').")]
    [InlineData("""[ { "left": "[R-1]", "right": "[R-2]" } ]""", "rules[0].relation must be one of >=, <=, =, !=, bothZeroOrNeither (found nothing).")]
    [InlineData("""[ { "left": "1", "relation": "=", "right": "2" } ]""", "rules[0] uses no answer id.")]
    [InlineData("""[ { "left": "[R-1]", "relation": "=", "right": "[R-2]", "tolerance": -1 } ]""", "rules[0].tolerance must be >= 0.")]
    [InlineData("""[ { "left": "[R-1]", "relation": "=", "right": "[R-2]", "severity": "Bad" } ]""",
        "rules[0].severity 'Bad' is not a severity (Information, Warning, Error, Fatal).")]
    [InlineData("""[ { "left": "[R-1]", "relation": "=", "right": "[R-2]", "severity": "2" } ]""", "rules[0].severity '2' is not a severity")]
    [InlineData("""[ { "left": "[R-1]", "relation": "=", "right": "[R-2]", "severity": "" } ]""", "rules[0].severity '' is not a severity")]
    [InlineData("""[ { "left": "[R-1]+[R-2]", "relation": "=", "right": "[R-3]" }, { "left": "[R-1] + [R-2]", "relation": "=", "right": "[R-3]" } ]""",
        "rules[1] repeats rules[0].")]
    [InlineData("""[ { "left": "[R-1]", "relation": "=", "right": "[R-2]", "severty": "Error" } ]""", "could not be parsed")]
    public void InvalidRule_IsRejectedWithItsReason(string rules, string expected)
    {
        var act = () => Load(rules);
        act.Should().Throw<ConfigException>().Which.Message.Should().Contain(expected);
    }

    [Fact]
    public void EveryProblem_IsReportedAtOnce()
    {
        var json = File("""[ { "left": "", "relation": "?", "right": "[R-2]" }, { "left": "[R-1", "relation": "=", "right": "[R-2]" } ]""",
            questionnaire: "gd", version: "v01");

        var act = () => ConsistencyRuleList.Load(json.ToJsonString(), RlqV02);

        act.Should().Throw<ConfigException>().Which.Message.Should()
            .Contain("questionnaire must be 'rlq' to match the structure file (found 'gd').")
            .And.Contain("version must be 'v02' to match the structure file (found 'v01').")
            .And.Contain("rules[0].left must not be empty.")
            .And.Contain("rules[0].relation must be one of")
            .And.Contain("rules[1].left '[R-1'");
    }

    [Fact]
    public void MissingRules_IsRejected()
    {
        var act = () => ConsistencyRuleList.Load("""{ "questionnaire": "rlq", "version": "v02" }""", RlqV02);
        act.Should().Throw<ConfigException>().Which.Message.Should().Contain("rules is required (use [] for none).");
    }

    [Fact]
    public void TemplateProblems_NamesUnknownAndNonNumericAnswers()
    {
        var list = Load("""
            [ { "left": "[R-1]", "relation": ">=", "right": "[R-2] + [R-3]" },
              { "left": "[R-1]", "relation": ">=", "right": "[R-4] + [R-5]" } ]
            """);

        list.TemplateProblems([("R-1", "WholeNumber"), ("R-2", "Decimal"), ("R-3", "List"), ("R-4", null)]).Should().Equal(
            "not in the empty template: R-5",
            "not a numeric answer (WholeNumber or Decimal) in the empty template: R-3, R-4");
    }

    [Fact]
    public void TemplateProblems_NoneWhenEveryAnswerIsNumeric() =>
        Load("""[ { "left": "[R-1]", "relation": ">=", "right": "[R-2]" } ]""")
            .TemplateProblems([("R-1", "WholeNumber"), ("R-2", "Decimal")]).Should().BeEmpty();
}
