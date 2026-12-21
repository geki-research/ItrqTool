using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Clq;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Checks;

/// <summary>
/// <see cref="QuestionTextAlteredCell{T}"/>: a response question text that differs from the empty template's, one
/// finding per text cell. The questions are aligned with <see cref="XrefIdOnlyAligner"/>, so the comparison is the real one.
/// </summary>
public sealed class QuestionTextAlteredCellTests
{
    private const string AlteredId = "static-cell.reference-text-altered";

    private sealed record Q(int RowNumber, string? XrefId, string OriginalText) : IAlignmentIdentity
    {
        public int? TextRow { get; init; } = RowNumber;
        public string QuestionText => OriginalText;
        public string SectionName => "Section";
        public string? QuestionNumber { get; init; } = "7";
        public string? ProvidedBy { get; init; } = "Unit A";
        public string? RequestedType { get; init; } = "Number";
    }

    private static QuestionTextAlteredCell<Q> Check(bool withRequestedData = true) =>
        new(q => q.TextRow, q => q.ProvidedBy, "D", withRequestedData ? q => q.RequestedType : null);

    private static IReadOnlyList<ValidationFinding> Run(
        Q[] current, Q[] template, bool withRequestedData = true, Dictionary<string, FindingEvaluation>? overrides = null)
    {
        var check = Check(withRequestedData);
        return check.Run(
            XrefIdOnlyAligner.Align(current, template, []),
            new FindingEmitter(overrides ?? [], new FindingCatalogue(check.Descriptors)));
    }

    [Fact]
    public void Descriptor_HasTheIdCheckAndSeverityOfClq()
    {
        var descriptor = Check().Descriptors.Should().ContainSingle().Subject;
        var clq = ClqBaselineFindings.Descriptor(ClqBaselineFinding.ReferenceTextAltered);

        descriptor.Id.Should().Be(AlteredId).And.Be(clq.Id);
        descriptor.Check.Should().Be(ValidationCheck.FrozenValue).And.Be(clq.Check);
        descriptor.DefaultEvaluation.Should().Be(FindingEvaluation.Warning).And.Be(clq.DefaultEvaluation);
    }

    [Fact]
    public void ChangedText_OneWarningQuotingBothTexts()
    {
        var finding = Run([new Q(11, "Q1", "Number of staff (FTE)")], [new Q(11, "Q1", "Number of\nstaff")])
            .Should().ContainSingle().Subject;

        finding.Evaluation.Should().Be(FindingEvaluation.Warning);
        finding.Check.Should().Be(ValidationCheck.FrozenValue);
        finding.CellAddresses.Should().Be("D11");
        finding.QuestionNumber.Should().Be("7");
        finding.QuestionText.Should().Be("Number of staff (FTE)");
        finding.RequestedData.Should().Be("Number");
        finding.ProvidedBy.Should().Be("Unit A");
        finding.CheckResult.Should().Be(
            "Frozen reference text differs from the template in: question text." +
            "\nExpected (template): Number·of¬staff" +
            "\nActual (response): Number·of·staff·(FTE)");
    }

    [Fact]
    public void UnchangedText_NoFinding() =>
        Run([new Q(11, "Q1", "Text")], [new Q(11, "Q1", "Text")]).Should().BeEmpty();

    [Fact]
    public void TrailingSpace_IsReported() =>
        Run([new Q(11, "Q1", "Text ")], [new Q(11, "Q1", "Text")])
            .Should().ContainSingle().Which.CheckResult.Should().EndWith("Actual (response): Text·");

    [Fact]
    public void QuestionNotInTheTemplate_IsNotCompared() =>
        Run([new Q(11, "New", "Other")], [new Q(11, "Q1", "Text")]).Should().BeEmpty();

    [Fact]
    public void MovedQuestion_IsReportedAtItsRowInTheResponse() =>
        Run([new Q(14, "Q1", "Other")], [new Q(11, "Q1", "Text")])
            .Should().ContainSingle().Which.CellAddresses.Should().Be("D14");

    // RLQ reads an emptied cell as "".
    [Fact]
    public void EmptiedCell_NamesTheQuestionByTheTemplateText()
    {
        var finding = Run([new Q(11, "Q1", "")], [new Q(11, "Q1", "Text")]).Should().ContainSingle().Subject;

        finding.CellAddresses.Should().Be("D11");
        finding.QuestionText.Should().Be("Text");
        finding.CheckResult.Should().EndWith("Expected (template): Text\nActual (response): (empty)");
    }

    // GD carries the neighbour's text down to a question whose own text cell was emptied.
    [Fact]
    public void EmptiedCell_DoesNotQuoteTheNeighboursText()
    {
        var finding = Run(
                [new Q(4, "Q1", "First"), new Q(11, "Q2", "First") { TextRow = 4 }],
                [new Q(4, "Q1", "First"), new Q(11, "Q2", "Second")])
            .Should().ContainSingle().Subject;

        finding.CellAddresses.Should().Be("D11");
        finding.QuestionText.Should().Be("Second");
        finding.CheckResult.Should().EndWith("Expected (template): Second\nActual (response): (empty)");
    }

    // The first question of a section: no text above it either.
    [Fact]
    public void EmptiedCell_WithoutAnyTextAbove() =>
        Run([new Q(11, "Q1", "") { TextRow = null }], [new Q(11, "Q1", "Text")])
            .Should().ContainSingle().Which.CellAddresses.Should().Be("D11");

    [Theory]
    [InlineData("Other", 26, "Actual (response): Other")]    // the shared text was changed
    [InlineData("Neighbour", 20, "Actual (response): (empty)")]   // it was emptied
    public void TextSharedBySeveralQuestions_OneFindingAtTheTextCell(string text, int textRow, string expectedEnd)
    {
        // Two rows further down than in the template, so the text cell is D26.
        var finding = Run(
                [new Q(26, "Q1", text) { TextRow = textRow }, new Q(29, "Q2", text) { TextRow = textRow }],
                [new Q(24, "Q1", "Text"), new Q(27, "Q2", "Text") { TextRow = 24 }])
            .Should().ContainSingle().Subject;

        finding.CellAddresses.Should().Be("D26");
        finding.CheckResult.Should().EndWith(expectedEnd);
    }

    [Fact]
    public void TextTypedIntoALowerCellOfASharedText_IsReportedThere()
    {
        var finding = Run(
                [new Q(24, "Q1", "Text"), new Q(27, "Q2", "Typed")],
                [new Q(24, "Q1", "Text"), new Q(27, "Q2", "Text") { TextRow = 24 }])
            .Should().ContainSingle().Subject;

        finding.CellAddresses.Should().Be("D27");
        finding.CheckResult.Should().EndWith("Actual (response): Typed");
    }

    [Fact]
    public void TwoTextsChanged_TwoFindings() =>
        Run([new Q(4, "Q1", "A2"), new Q(5, "Q2", "B2")], [new Q(4, "Q1", "A"), new Q(5, "Q2", "B")])
            .Select(f => f.CellAddresses).Should().Equal("D4", "D5");

    [Fact]
    public void SeverityOverride_AndNotApplicableRequestedData_Apply()
    {
        var finding = Run([new Q(11, "Q1", "Other")], [new Q(11, "Q1", "Text")], withRequestedData: false,
                new() { [AlteredId] = FindingEvaluation.Error })
            .Should().ContainSingle().Subject;

        finding.Evaluation.Should().Be(FindingEvaluation.Error);
        finding.RequestedData.Should().Be("N/A");
    }
}
