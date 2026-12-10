using FluentAssertions;
using ItrqTool.Tasks.GeneralData;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralData;

public sealed class GdDvMessagesTests
{
    private static readonly GdDvRule YesNo =
        new("List", null, "\"Yes,No\"", null, ["Yes", "No"]);

    [Fact]
    public void NoTemplateCounterpart_NamesTheResponseRule()
    {
        GdDvMessages.NotConformant("Maybe", "H4", YesNo, template: null)
            .Should().Be("Value 'Maybe' at H4 is not allowed by the data-validation rule: List: Yes | No.");
    }

    [Fact]
    public void TemplateWithoutRule_ShowsNoRuleAsExpected()
    {
        GdDvMessages.NotConformant("Maybe", "H4", YesNo, new GdDvRule(null, null, null, null, null))
            .Should().Be("Value 'Maybe' at H4 is not allowed by the data-validation rule. " +
                         "Expected (template): no rule. Actual (response): List: Yes | No.");
    }

    [Fact]
    public void Describe_ListWithoutResolvedValues_ShowsItsSource()
    {
        GdDvMessages.Describe(new GdDvRule("List", null, "=$Z$1:$Z$3", null, null))
            .Should().Be("List: =$Z$1:$Z$3");
    }

    [Fact]
    public void Describe_DecimalBetween()
    {
        GdDvMessages.Describe(new GdDvRule("Decimal", "Between", "0", "100", null))
            .Should().Be("Decimal, between, 0 and 100");
    }

    [Fact]
    public void RuleChanged_ShowsExpectedAndActual()
    {
        GdDvMessages.RuleChanged("H11",
                response: new GdDvRule("WholeNumber", "EqualOrGreaterThan", "5", null),
                template: new GdDvRule("WholeNumber", "EqualOrGreaterThan", "0", null))
            .Should().Be("Data-validation rule at H11 differs from the template. " +
                         "Expected (template): Whole number, greater than or equal to, 0. " +
                         "Actual (response): Whole number, greater than or equal to, 5.");
    }

    [Fact]
    public void RuleChanged_SameReadableForm_FallsBackToRawFields()
    {
        // Only the list spacing differs: both read "List: Yes | No".
        GdDvMessages.RuleChanged("L11",
                response: new GdDvRule("List", null, "\"Yes, No\"", null),
                template: new GdDvRule("List", null, "\"Yes,No\"", null))
            .Should().Be("Data-validation rule at L11 differs from the template. " +
                         "Expected (template): type 'List', operator (none), formula1 '\"Yes,No\"', formula2 (none). " +
                         "Actual (response): type 'List', operator (none), formula1 '\"Yes, No\"', formula2 (none).");
    }
}
