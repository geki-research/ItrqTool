using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

// GdV02MalformedKeyCheck = the core MalformedKeyCheck with the column chosen per workbook: the v02
// current/template keys live in R, the v01 previous keys in Q.
public sealed class GdV02MalformedKeyCheckTests
{
    private static readonly MalformedKey[] Keys =
    [
        new(ValidationWorkbook.CurrentResponse,  5, null,  MalformedKeyReason.Blank),
        new(ValidationWorkbook.EmptyTemplate,    6, "dup", MalformedKeyReason.Duplicate),
        new(ValidationWorkbook.PreviousResponse, 7, "a::", MalformedKeyReason.Unparseable),
    ];

    private static IReadOnlyList<ValidationFinding> Run<T>(IExtensionCheck<T> check) where T : class, IAlignmentIdentity
    {
        var emitter = new FindingEmitter(
            new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors));
        return check.Run(new AlignmentResult<T>([], [], Keys), emitter);
    }

    [Fact]
    public void PreviousWorkbookKey_UsesPreviousColumn_OthersUseCurrentColumn()
    {
        var findings = Run(new GdV02MalformedKeyCheck("R", "Q"));

        findings.Select(f => f.CellAddresses).Should().Equal("R5", "R6", "Q7");
        findings.Should().OnlyContain(f => f.Evaluation == FindingEvaluation.Fatal && f.Check == ValidationCheck.Structure);
        findings[2].CheckResult.Should().Contain("the previous response").And.Contain("unparseable ('a::')");
    }

    [Fact]
    public void SameColumnTwice_IsIdenticalToCoreMalformedKeyCheck()
    {
        var v02  = Run(new GdV02MalformedKeyCheck("R", "R"));
        var core = Run(new MalformedKeyCheck<GdV02Question>("R"));

        v02.Should().Equal(core);
        new GdV02MalformedKeyCheck("R", "R").Descriptors.Should()
            .BeEquivalentTo(new MalformedKeyCheck<GdV02Question>("R").Descriptors);
    }

    [Fact]
    public void BlankColumns_AreRejected()
    {
        FluentActions.Invoking(() => new GdV02MalformedKeyCheck(" ", "Q")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new GdV02MalformedKeyCheck("R", "")).Should().Throw<ArgumentException>();
    }
}
