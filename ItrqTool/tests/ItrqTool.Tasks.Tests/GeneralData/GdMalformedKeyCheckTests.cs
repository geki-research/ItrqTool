using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralData;

// GdMalformedKeyCheck<T> = the core MalformedKeyCheck with the column chosen per workbook: the previous
// response's keys are addressed at its own structure file's XrefId column (v02 task: R current/template,
// Q previous; v01 task: whatever the two v01 structure files say).
public sealed class GdMalformedKeyCheckTests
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
        var findings = Run(new GdMalformedKeyCheck<GdV02Question>("R", "Q"));

        findings.Select(f => f.CellAddresses).Should().Equal("R5", "R6", "Q7");
        findings.Should().OnlyContain(f => f.Evaluation == FindingEvaluation.Fatal && f.Check == ValidationCheck.Structure);
        findings[2].CheckResult.Should().Contain("the previous response").And.Contain("unparseable ('a::')");
    }

    [Fact]
    public void V01_PreviousWorkbookKey_UsesPreviousColumn()
    {
        var findings = Run(new GdMalformedKeyCheck<GdV01Question>("Q", "R"));

        findings.Select(f => f.CellAddresses).Should().Equal("Q5", "Q6", "R7");
    }

    [Fact]
    public void SameColumnTwice_IsIdenticalToCoreMalformedKeyCheck_V02()
    {
        var gd   = Run(new GdMalformedKeyCheck<GdV02Question>("R", "R"));
        var core = Run(new MalformedKeyCheck<GdV02Question>("R"));

        gd.Should().Equal(core);
        new GdMalformedKeyCheck<GdV02Question>("R", "R").Descriptors.Should()
            .BeEquivalentTo(new MalformedKeyCheck<GdV02Question>("R").Descriptors);
    }

    // VCP guard: GD v01 validation used the core MalformedKeyCheck before; with one structure file
    // (equal columns) the shared check must produce the same descriptors and findings.
    [Fact]
    public void SameColumnTwice_IsIdenticalToCoreMalformedKeyCheck_V01()
    {
        var gd   = Run(new GdMalformedKeyCheck<GdV01Question>("Q", "Q"));
        var core = Run(new MalformedKeyCheck<GdV01Question>("Q"));

        gd.Should().Equal(core);
        new GdMalformedKeyCheck<GdV01Question>("Q", "Q").Descriptors.Should()
            .BeEquivalentTo(new MalformedKeyCheck<GdV01Question>("Q").Descriptors);
    }

    [Fact]
    public void BlankColumns_AreRejected()
    {
        FluentActions.Invoking(() => new GdMalformedKeyCheck<GdV02Question>(" ", "Q")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => new GdMalformedKeyCheck<GdV02Question>("R", "")).Should().Throw<ArgumentException>();
    }
}
