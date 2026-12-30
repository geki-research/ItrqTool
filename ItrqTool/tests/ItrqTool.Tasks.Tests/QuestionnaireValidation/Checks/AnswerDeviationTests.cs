using FluentAssertions;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Checks;

/// <summary>How the RLQ and GD deviation checks read an answer that is stored as text.</summary>
public sealed class AnswerDeviationTests
{
    [Theory]
    [InlineData("2,5", 2.5)]
    [InlineData(" 9,1 ", 9.1)]
    [InlineData("-2,5", -2.5)]
    [InlineData("0,125", 0.125)]          // a group of thousands doesn't start with 0
    [InlineData("1234,567", 1234.567)]    // nor has it four digits
    [InlineData("1,234", 1234)]           // could be either: read as thousands, as before
    [InlineData("1,713,402.75", 1713402.75)]
    [InlineData("2.5", 2.5)]
    [InlineData("42", 42)]
    public void NumberText(string text, double expected)
    {
        AnswerDeviation.TryResolve(null, text, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Theory]
    [InlineData("n/a")]
    [InlineData("2,5 h")]
    [InlineData("")]
    [InlineData(null)]
    public void NoNumber(string? text) => AnswerDeviation.TryResolve(null, text, out _).Should().BeFalse();

    [Fact]
    public void TheCellsOwnNumberWins_UnlessItIsNotFinite()
    {
        AnswerDeviation.TryResolve(2.5, "25", out var value).Should().BeTrue();
        value.Should().Be(2.5);
        AnswerDeviation.TryResolve(double.NaN, "25", out value).Should().BeTrue();
        value.Should().Be(25);
    }
}
