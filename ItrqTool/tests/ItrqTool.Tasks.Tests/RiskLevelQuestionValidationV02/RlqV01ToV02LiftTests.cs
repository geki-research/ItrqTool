using FluentAssertions;
using ItrqTool.Tasks.RiskLevelQuestionValidationV01;
using ItrqTool.Tasks.RiskLevelQuestionValidationV02;
using Xunit;

namespace ItrqTool.Tasks.Tests.RiskLevelQuestionValidationV02;

// RlqV01ToV02Lift carries a v01 previous response into v02 shape. It must be lossless (every RlqV01Question
// field, incl. the native H value and the patched DV fields) and add only HowExplanation = null.
public sealed class RlqV01ToV02LiftTests
{
    private static readonly RlqExplanationRow Expl = new("Why?", "Last year", "This year", 12);

    // Every field distinct and non-null, so a swapped mapping cannot pass unnoticed.
    private static RlqV01Question FullQuestion() => new(
        RowNumber: 12, XrefId: "R-SEC-01", OriginalText: "original", QuestionText: "question",
        SectionName: "section", QuestionNumber: "1.2", Guidance: "guidance", RequestedType: "Count",
        PreviousAnswer: "9", Answer: "1,5",
        AnswerDvType: "Decimal", AnswerDvFormula: "0", AnswerDvOperator: "Between", AnswerDvFormula2: "100",
        MaterialChange: "Yes", MaterialChangeDvType: "List", MaterialChangeDvFormula: "\"No,Yes\"",
        MaterialChangeDvOperator: "mc-op", MaterialChangeDvFormula2: "mc-f2",
        ProvidedBy: "Unit-A", ExplanationRows: [Expl],
        AnswerDvListValues: ["a1", "a2"], MaterialChangeDvListValues: ["No", "Yes"], AnswerNativeValue: 1.5);

    [Fact]
    public void Lift_CopiesEveryField_AndSetsHowExplanationNull()
    {
        var q = FullQuestion();

        var lifted = RlqV01ToV02Lift.Lift(q);

        lifted.Should().BeEquivalentTo(q);
        lifted.HowExplanation.Should().BeNull();
        lifted.AnswerNativeValue.Should().Be(1.5);
    }

    [Fact]
    public void RlqV02Question_HasEveryV01Property_WithTheSameType()
    {
        // Guards "lossless" against drift: a field added to RlqV01Question must also exist on RlqV02Question.
        var v02 = typeof(RlqV02Question).GetProperties().ToDictionary(p => p.Name, p => p.PropertyType);
        foreach (var p in typeof(RlqV01Question).GetProperties())
            v02.Should().ContainKey(p.Name).WhoseValue.Should().Be(p.PropertyType, p.Name);
    }

    [Fact]
    public void LiftList_KeepsOrder_AndPassesBlankAndDuplicateKeysThrough()
    {
        var q = FullQuestion();

        var lifted = RlqV01ToV02Lift.Lift([q, q with { RowNumber = 13, XrefId = null }, q with { RowNumber = 14 }]);

        lifted.Select(x => (x.RowNumber, x.XrefId)).Should().Equal((12, "R-SEC-01"), (13, null), (14, "R-SEC-01"));
    }
}
