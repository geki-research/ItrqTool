using FluentAssertions;
using ItrqTool.Tasks.QuestionnaireValidation.Messages;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Messages;

public sealed class DeviationMessagesTests
{
    private const string First =
        "The value in cell H4 (100) indicates a significant relative change compared to the previous value (5).";

    [Fact]
    public void MaterialChangeAnswered_QuotesIt() =>
        DeviationMessages.SignificantRelativeChange("H4", "100", "5", hasMaterialChangeQuestion: true, materialChange: "Yes")
            .Should().Be(First + " The question 'material change of definition' is answered with 'Yes'.");

    [Fact]
    public void MaterialChangeNo_QuotesIt() =>
        DeviationMessages.SignificantRelativeChange("H4", "100", "5", true, "No")
            .Should().Be(First + " The question 'material change of definition' is answered with 'No'.");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void MaterialChangeBlank_SaysNotAnswered(string? materialChange) =>
        DeviationMessages.SignificantRelativeChange("H4", "100", "5", true, materialChange)
            .Should().Be(First + " The question 'material change of definition' is not answered.");

    [Fact]
    public void NoMaterialChangeQuestion_FirstSentenceOnly() =>
        DeviationMessages.SignificantRelativeChange("H4", "100", "5", hasMaterialChangeQuestion: false, materialChange: "Yes")
            .Should().Be(First);

    [Fact]
    public void ValuesAreTrimmed() =>
        DeviationMessages.SignificantRelativeChange("H4", " 100 ", " 5 ", true, " Yes ")
            .Should().Be(First + " The question 'material change of definition' is answered with 'Yes'.");
}
