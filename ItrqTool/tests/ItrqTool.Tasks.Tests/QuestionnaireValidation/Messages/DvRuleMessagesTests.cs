using FluentAssertions;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Messages;

public sealed class DvRuleMessagesTests
{
    private static readonly DvRule YesNo =
        new("List", null, "\"Yes,No\"", null, ["Yes", "No"]);

    [Fact]
    public void NoTemplateCounterpart_NamesTheResponseRule()
    {
        DvRuleMessages.NotConformant("Maybe", "H4", YesNo, template: null)
            .Should().Be("Value 'Maybe' at H4 is not allowed by the data-validation rule: List: Yes | No.");
    }

    [Fact]
    public void TemplateWithoutRule_ShowsNoRuleAsExpected()
    {
        DvRuleMessages.NotConformant("Maybe", "H4", YesNo, new DvRule(null, null, null, null, null))
            .Should().Be("Value 'Maybe' at H4 is not allowed by the data-validation rule. " +
                         "Expected (template): no rule. Actual (response): List: Yes | No.");
    }

    [Fact]
    public void Describe_ListWithoutResolvedValues_ShowsItsSource()
    {
        DvRuleMessages.Describe(new DvRule("List", null, "=$Z$1:$Z$3", null, null))
            .Should().Be("List: =$Z$1:$Z$3");
    }

    [Fact]
    public void Describe_DecimalBetween()
    {
        DvRuleMessages.Describe(new DvRule("Decimal", "Between", "0", "100", null))
            .Should().Be("Decimal, between, 0 and 100");
    }

    [Fact]
    public void RuleChanged_ShowsExpectedAndActual()
    {
        DvRuleMessages.RuleChanged("H11",
                response: new DvRule("WholeNumber", "EqualOrGreaterThan", "5", null),
                template: new DvRule("WholeNumber", "EqualOrGreaterThan", "0", null))
            .Should().Be("Data-validation rule at H11 differs from the template. " +
                         "Expected (template): Whole number, greater than or equal to, 0. " +
                         "Actual (response): Whole number, greater than or equal to, 5.");
    }

    [Fact]
    public void RuleChanged_Subject_OpensTheSentence()
    {
        DvRuleMessages.RuleChanged("H68",
                response: new DvRule("Decimal", "Between", "0", "50", null),
                template: new DvRule("Decimal", "Between", "0", "100", null),
                subject: "Answer-cell data-validation rule")
            .Should().Be("Answer-cell data-validation rule at H68 differs from the template. " +
                         "Expected (template): Decimal, between, 0 and 100. " +
                         "Actual (response): Decimal, between, 0 and 50.");
    }

    [Fact]
    public void RuleChanged_SameReadableForm_FallsBackToRawFields()
    {
        // Only the list spacing differs: both read "List: Yes | No".
        DvRuleMessages.RuleChanged("L11",
                response: new DvRule("List", null, "\"Yes, No\"", null),
                template: new DvRule("List", null, "\"Yes,No\"", null))
            .Should().Be("Data-validation rule at L11 differs from the template. " +
                         "Expected (template): type 'List', operator (none), formula1 '\"Yes,No\"', formula2 (none). " +
                         "Actual (response): type 'List', operator (none), formula1 '\"Yes, No\"', formula2 (none).");
    }
}
