using FluentAssertions;
using ItrqTool.Tasks.ControlLevelQuestionValidationV01;
using ItrqTool.Tasks.ControlLevelQuestionValidationV02;
using Xunit;

namespace ItrqTool.Tasks.Tests.ControlLevelQuestionValidationCrossVersion;

// ClqV01ToV02Lift and ClqV02ToV01Lift carry a previous response into the current year's version. Every shared
// field must be copied; the answer-stability fields are null (v01 → v02) or dropped (v02 → v01).
public sealed class ClqLiftTests
{
    // Every field distinct and non-null, so a swapped mapping cannot pass unnoticed.
    private static ClqV01Question V01() => new(
        RowNumber: 12, XrefId: "C-01", QuestionNumber: "1.2", QuestionText: "question", OriginalText: "original",
        ChapterName: "chapter", SectionName: "section", Guidance: "guidance", PreviousAnswer: "4", Answer: "3",
        Strengths: "strengths", Weaknesses: "weaknesses", ProvidedBy: "Unit-A",
        AnswerDvType: "List", AnswerDvFormula: "\"1,2\"", AnswerDvOperator: "op", AnswerDvFormula2: "f2",
        NumberFormatUnrecognized: true);

    private static ClqV02Question V02() => new(
        RowNumber: 12, XrefId: "C-01", QuestionNumber: "1.2", QuestionText: "question", OriginalText: "original",
        ChapterName: "chapter", SectionName: "section", Guidance: "guidance", PreviousAnswer: "4", Answer: "3",
        Strengths: "strengths", Weaknesses: "weaknesses", ProvidedBy: "Unit-A",
        AnswerDvType: "List", AnswerDvFormula: "\"1,2\"", AnswerDvOperator: "op", AnswerDvFormula2: "f2",
        NumberFormatUnrecognized: true,
        AnswerStability: "No", AnswerStabilityDvType: "sList", AnswerStabilityDvFormula: "sF",
        AnswerStabilityDvOperator: "sOp", AnswerStabilityDvFormula2: "sF2");

    [Fact]
    public void V01ToV02_CopiesEveryField_AndLeavesStabilityNull() =>
        ClqV01ToV02Lift.Lift(V01()).Should().Be(V02() with
        {
            AnswerStability = null, AnswerStabilityDvType = null, AnswerStabilityDvFormula = null,
            AnswerStabilityDvOperator = null, AnswerStabilityDvFormula2 = null,
        });

    [Fact]
    public void V02ToV01_CopiesEverySharedField() =>
        ClqV02ToV01Lift.Lift(V02()).Should().Be(V01());

    // Guards the lifts against drift: a field added to either record must be considered in both of them.
    [Fact]
    public void V02HasEveryV01Property_AndOnlyTheStabilityFieldsMore()
    {
        var v01 = typeof(ClqV01Question).GetProperties().ToDictionary(p => p.Name, p => p.PropertyType);
        var v02 = typeof(ClqV02Question).GetProperties().ToDictionary(p => p.Name, p => p.PropertyType);

        foreach (var (name, type) in v01)
            v02.Should().ContainKey(name).WhoseValue.Should().Be(type, name);
        v02.Keys.Except(v01.Keys).Should().HaveCount(5).And.OnlyContain(n => n.StartsWith("AnswerStability"));
    }

    [Fact]
    public void Lists_KeepOrder_AndPassBlankAndDuplicateKeysThrough()
    {
        (int, string?)[] expected = [(12, "C-01"), (13, null), (14, "C-01")];

        ClqV01ToV02Lift.Lift([V01(), V01() with { RowNumber = 13, XrefId = null }, V01() with { RowNumber = 14 }])
            .Select(q => (q.RowNumber, q.XrefId)).Should().Equal(expected);
        ClqV02ToV01Lift.Lift([V02(), V02() with { RowNumber = 13, XrefId = null }, V02() with { RowNumber = 14 }])
            .Select(q => (q.RowNumber, q.XrefId)).Should().Equal(expected);
    }
}
