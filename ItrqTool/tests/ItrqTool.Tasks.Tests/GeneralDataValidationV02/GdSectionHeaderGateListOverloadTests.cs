using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralDataValidationV01;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

// The list overload exists so GD v02 validation (v02 current/template, v01 previous) can share the
// v01 section-header gate. The GdV01ParseResult overload delegates to it, so the parity test below
// pins the list overload's output (cells, order, severity, wording); the regression guard that v01's
// behaviour is unchanged is the integration suite GdV01SectionHeaderMismatchTests.
public sealed class GdSectionHeaderGateListOverloadTests
{
    private static readonly IReadOnlyDictionary<string, FindingEvaluation> NoOverrides =
        new Dictionary<string, FindingEvaluation>();

    private static readonly GdSectionHeaderMismatch CurMismatch  = new(3, "D", "G-CO", "Wrong");
    private static readonly GdSectionHeaderMismatch TmplMismatch = new(10, "D", "G-ST", null);
    private static readonly GdSectionHeaderMismatch PrevMismatch = new(44, "D", "G-FI", "Other");

    private static GdV01ParseResult WithMismatches(params GdSectionHeaderMismatch[] m) => new([], [], m);

    [Fact]
    public void ListOverload_MatchesParseResultOverload_FindingForFinding()
    {
        var viaParseResults = GdSectionHeaderGate.Verify(
            WithMismatches(CurMismatch), WithMismatches(TmplMismatch), WithMismatches(PrevMismatch), NoOverrides);

        var viaLists = GdSectionHeaderGate.Verify(
            [CurMismatch], [TmplMismatch], [PrevMismatch], NoOverrides);

        viaLists.Should().Equal(viaParseResults);
        viaLists.Select(f => f.CellAddresses).Should().Equal("D3", "D10", "D44");
        viaLists.Should().OnlyContain(f => f.Evaluation == FindingEvaluation.Fatal);
        viaLists[1].CheckResult.Should().Contain("the empty template").And.Contain("is blank");
    }

    [Fact]
    public void ListOverload_NoMismatches_ReturnsEmpty()
    {
        GdSectionHeaderGate.Verify([], [], [], NoOverrides).Should().BeEmpty();
    }
}
