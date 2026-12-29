using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Tasks.Shared;
using Xunit;

namespace ItrqTool.Tasks.Tests.Shared;

public sealed class OverlappingRuleMessagesTests
{
    private static readonly DvRuleSpec First = new("List", null, "\"a,b\"", null), Second = new("List", null, "\"c\"", null);

    [Fact]
    public void OnWrite_GivesOneWarningPerPairOfRules_EachRangeOnce()
    {
        var messages = OverlappingRuleMessages.OnWrite(@"C:\x\t.xlsx",
        [
            new("S", "K4", First, Second), new("S", "K4", First, Second), new("S", "M1:M3", First, Second),
            new("S", "P1", Second, First), new("Other", "K4", First, Second),
        ]).ToList();

        messages.Should().OnlyContain(m => m.Severity == MessageSeverity.Warning);
        messages.Select(m => m.Text).Should().Equal(
            "t.xlsx, 'S'!K4, M1:M3: two data-validation rules. Excel enforces the first: List: a | b. It ignores the second: List: c. The output keeps only the enforced rule.",
            "t.xlsx, 'S'!P1: two data-validation rules. Excel enforces the first: List: c. It ignores the second: List: a | b. The output keeps only the enforced rule.",
            "t.xlsx, 'Other'!K4: two data-validation rules. Excel enforces the first: List: a | b. It ignores the second: List: c. The output keeps only the enforced rule.");
    }

    [Fact]
    public void ALongListOfRangesIsCut()
    {
        var rules = Enumerable.Range(1, 25).Select(i => new OverlappingRule("S", $"K{2 * i}", First, Second));

        OverlappingRuleMessages.OnWrite("t.xlsx", rules).Should().ContainSingle()
            .Which.Text.Should().Contain("K38, K40 and 5 more: two data-validation rules.");
    }
}
