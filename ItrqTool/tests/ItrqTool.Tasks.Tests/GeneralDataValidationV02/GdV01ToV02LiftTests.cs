using FluentAssertions;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

// GdV01ToV02Lift carries a v01 previous response into v02 shape for GD v02 validation. It must be
// lossless (every GdAnswer field, incl. the native H value and the DV fields the v01 patcher stamped)
// and add only HowExplanation = null.
public sealed class GdV01ToV02LiftTests
{
    private static readonly GdExplanationRow Expl = new("Why?", "Last year", "This year", 12);

    private static GdAnswer FullAnswer() => new(
        AnswerId: "A-01", AnchorRow: 12, PreviousAnswer: "9", Answer: "1,5", MaterialChange: "Yes",
        ProvidedBy: "Unit-A", Explanations: [Expl],
        // Every field distinct and non-null, so a swapped mapping cannot pass unnoticed.
        AnswerDvType: "Decimal", AnswerDvFormula: "0", AnswerDvOperator: "Between", AnswerDvFormula2: "100",
        MaterialChangeDvType: "List", MaterialChangeDvFormula: "\"No,Yes\"",
        MaterialChangeDvOperator: "mc-op", MaterialChangeDvFormula2: "mc-f2",
        AnswerDvListValues: ["a1", "a2"], MaterialChangeDvListValues: ["No", "Yes"],
        AnswerNativeValue: 1.5, RequestedType: "Number of FTEs");

    [Fact]
    public void LiftAnswer_CopiesEveryField_AndSetsHowExplanationNull()
    {
        var a = FullAnswer();

        var lifted = GdV01ToV02Lift.Lift(a);

        lifted.Should().BeEquivalentTo(a, o => o.ExcludingMissingMembers());
        lifted.HowExplanation.Should().BeNull();
        lifted.AnswerNativeValue.Should().Be(1.5);
        lifted.RequestedType.Should().Be("Number of FTEs");
        lifted.Explanations.Should().Equal(Expl);
    }

    [Fact]
    public void GdV02Answer_HasEveryGdAnswerProperty_WithTheSameType()
    {
        // Guards "lossless" against drift: a field added to GdAnswer must also exist on GdV02Answer.
        var v02 = typeof(GdV02Answer).GetProperties().ToDictionary(p => p.Name, p => p.PropertyType);
        foreach (var p in typeof(GdAnswer).GetProperties().Where(p => p.Name != "EqualityContract"))
            v02.Should().ContainKey(p.Name).WhoseValue.Should().Be(p.PropertyType, p.Name);
    }

    [Fact]
    public void LiftQuestion_CopiesIdentity_AndLiftsAnswersInOrder()
    {
        var a1 = FullAnswer();
        var a2 = a1 with { AnswerId = "A-02", AnchorRow = 13 };
        var q = new GdV01Question(11, "G-ST-01", "Orig text", "Orig text", "Staff", "1", [a1, a2]);

        var lifted = GdV01ToV02Lift.Lift(q);

        lifted.RowNumber.Should().Be(11);
        lifted.XrefId.Should().Be("G-ST-01");
        lifted.OriginalText.Should().Be("Orig text");
        lifted.QuestionText.Should().Be("Orig text");
        lifted.SectionName.Should().Be("Staff");
        lifted.QuestionNumber.Should().Be("1");
        lifted.Answers.Select(x => x.AnswerId).Should().Equal("A-01", "A-02");
    }

    [Fact]
    public void LiftParseResult_PassesMalformedAndHeaderMismatchesThrough()
    {
        var malformed = new GdMalformedXref(20, "dup", GdMalformedXrefReason.Duplicate);
        var mismatch  = new GdSectionHeaderMismatch(10, "D", "Staff", "Staf");
        var q = new GdV01Question(11, "G-ST-01", "t", "t", "Staff", "1", [FullAnswer()]);

        var lifted = GdV01ToV02Lift.Lift(new GdV01ParseResult([q], [malformed], [mismatch]));

        lifted.Questions.Should().ContainSingle().Which.XrefId.Should().Be("G-ST-01");
        lifted.Malformed.Should().Equal(malformed);
        lifted.SectionHeaderMismatches.Should().Equal(mismatch);
    }
}
