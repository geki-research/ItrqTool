using System.Globalization;
using FluentAssertions;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Config;

public sealed class ConsistencyExpressionTests
{
    private static readonly Dictionary<string, double> Values = new()
    {
        ["A"] = 12, ["B"] = 3, ["C"] = 4, ["ZERO"] = 0, ["R-SY-07-01"] = 7, ["G-FI-02-01-1:A-02"] = 50,
    };

    private static ConsistencyExpression Parse(string text)
    {
        var parsed = ConsistencyExpression.TryParse(text, out var error);
        error.Should().BeNull();
        return parsed!;
    }

    [Theory]
    [InlineData("[A]", 12)]
    [InlineData("[A] + [B]", 15)]
    [InlineData("[A] - [B]", 9)]
    [InlineData("[A] * [B]", 36)]
    [InlineData("[A] / [B]", 4)]
    [InlineData("[A] + [B] * [C]", 24)]            // × before +
    [InlineData("[A] - [C] / 2", 10)]              // ÷ before −
    [InlineData("([A] + [B]) * [C]", 60)]
    [InlineData("[A] - [B] - [C]", 5)]             // left to right
    [InlineData("[A] / [B] / [C]", 1)]
    [InlineData("[A] - ([B] - [C])", 13)]
    [InlineData("-[A] + [B]", -9)]
    [InlineData("[A] * -[B]", -36)]
    [InlineData("--[A]", 12)]
    [InlineData("-([A] + [B])", -15)]
    [InlineData("0.5 * [A]", 6)]
    [InlineData("([A] - [B]) / [A] * 100", 75)]
    [InlineData("  [A]+[B]  ", 15)]
    [InlineData("[R-SY-07-01] - [B]", 4)]          // hyphens in an id are no subtraction
    [InlineData("[G-FI-02-01-1:A-02]", 50)]
    [InlineData("[ZERO] / [A]", 0)]
    public void Evaluates(string text, double expected) =>
        Parse(text).Evaluate(id => Values[id]).Should().BeApproximately(expected, 1e-12);

    [Theory]
    [InlineData("[A] / [ZERO]")]
    [InlineData("[A] / ([B] - [B])")]
    [InlineData("1 + [A] / [ZERO] * 0")]
    [InlineData("-([A] / [ZERO])")]
    [InlineData("[A] / (0.1 * [B] - 0.3)")]        // 0.1 * 3 - 0.3 is 5.6e-17 on doubles
    public void DivisionByZero_HasNoResult(string text) =>
        Parse(text).Evaluate(id => Values[id]).Should().BeNull();

    [Fact]
    public void ResultBeyondDouble_HasNoResult() =>
        Parse("[A] * [A]").Evaluate(_ => double.MaxValue).Should().BeNull();

    [Fact]
    public void AnswerIds_AreInOrderOfAppearance_EachOnce() =>
        Parse("[B] / ([A] + [B]) * [C]").AnswerIds.Should().Equal("B", "A", "C");

    [Theory]
    [InlineData("[A]", true)]
    [InlineData("100", true)]
    [InlineData("-[A]", false)]
    [InlineData("[A] + [B]", false)]
    public void IsSingleValue_OnlyWithoutCalculation(string text, bool expected) =>
        Parse(text).IsSingleValue.Should().Be(expected);

    [Fact]
    public void Render_ShowsTheCalculationWithUniformSpacing() =>
        Parse("( [A]-[B] )/[C]*100+-[A]").Render(id => $"<{id}>").Should().Be("(<A> - <B>) / <C> * 100 + -<A>");

    [Fact]
    public void ToString_IsTheSameForDifferentSpacing() =>
        Parse("[A]+[B]").ToString().Should().Be(Parse(" [A]  +  [B] ").ToString());

    // Positions count from 1.
    [Theory]
    [InlineData("", "must not be empty")]
    [InlineData("  ", "must not be empty")]
    [InlineData(null, "must not be empty")]
    [InlineData("R-SY-07", "unexpected 'R' (answer ids stand in square brackets, e.g. [R-SY-07]) (position 1)")]
    [InlineData("[A] % [B]", "unexpected '%' (answer ids stand in square brackets, e.g. [R-SY-07]) (position 5)")]
    [InlineData("[A", "'[' is not closed by ']' (position 1)")]
    [InlineData("[]", "'[]' must be [questionId] or [questionId:answerId] (position 1)")]
    [InlineData("[A] + [ B]", "'[ B]' must be [questionId] or [questionId:answerId] (position 7)")]
    [InlineData("[A:B:C]", "'[A:B:C]' must be [questionId] or [questionId:answerId] (position 1)")]
    [InlineData("[A:]", "'[A:]' must be [questionId] or [questionId:answerId] (position 1)")]
    [InlineData("[A [B]", "'[A [B]' must be [questionId] or [questionId:answerId] (position 1)")]
    [InlineData("[A] +", "an answer id or a number is missing at the end (position 6)")]
    [InlineData("[A] + * [B]", "an answer id or a number is missing before '*' (position 7)")]
    [InlineData("+[A]", "an answer id or a number is missing before '+' (position 1)")]
    [InlineData("()", "an answer id or a number is missing before ')' (position 2)")]
    [InlineData("[A] [B]", "an operator (+ - * /) is missing (position 5)")]
    [InlineData("([A] [B])", "an operator (+ - * /) is missing (position 6)")]
    [InlineData("([A] + [B]", "'(' is not closed by ')' (position 1)")]
    [InlineData("[A])", "')' has no matching '(' (position 4)")]
    [InlineData("0,5 * [A]", "'0,5' is not a number (use a decimal point, e.g. 0.5) (position 1)")]
    [InlineData("1.2.3 * [A]", "'1.2.3' is not a number (use a decimal point, e.g. 0.5) (position 1)")]
    [InlineData("5. * [A]", "'5.' is not a number (use a decimal point, e.g. 0.5) (position 1)")]
    [InlineData("[A] / 0", "division by the constant 0 (position 5)")]
    [InlineData("[A] / (2 - 2)", "division by the constant 0 (position 5)")]
    public void InvalidText_IsRejectedWithReasonAndPosition(string? text, string expected)
    {
        ConsistencyExpression.TryParse(text, out var error).Should().BeNull();
        error.Should().Be(expected);
    }

    [Fact]
    public void Numbers_AreReadTheSameInEveryCulture()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-DE");
        try { Parse("0.5 * [A]").Evaluate(id => Values[id]).Should().Be(6); }
        finally { CultureInfo.CurrentCulture = culture; }
    }
}
