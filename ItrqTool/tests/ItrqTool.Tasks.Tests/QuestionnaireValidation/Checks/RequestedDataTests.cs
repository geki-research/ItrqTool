using FluentAssertions;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Checks;
using ItrqTool.Tasks.QuestionnaireValidation.Config;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.QuestionnaireValidation.Checks;

// RequestedData of the generic checks: with a requestedDataSelector the finding carries the
// selected requested-type value as-is (blank stays blank); without one, and for the checks that
// are never about one question (MalformedKeyCheck, ConfiguredTriggerInDvList), it carries the
// emitter's not-applicable text ("N/A" by default, or the task's requestedDataNotApplicable).
// Also covers RequestedDataText (Resolve / Combine), RequestedDataParameter and the emitter text.
public sealed class RequestedDataTests
{
    private sealed record Q(
        int RowNumber,
        string? Value,
        string? RequestedType,
        string? XrefId = "X1",
        string? Trigger = null,
        string OriginalText = "orig",
        string QuestionText = "What?",
        string SectionName = "Section",
        string? QuestionNumber = "1") : IAlignmentIdentity;

    private static AlignedQuestion<Q> Aq(Q cur, WithinYearJoin within = WithinYearJoin.JoinedByXrefId, Q? template = null) =>
        new(Current: cur, WithinYear: within, TemplateMatch: template,
            RowShifted: false, TextMismatched: false,
            CrossYear: CrossYearOutcome.Neither, PreviousMatch: null,
            XrefIdCounterpart: null, MatcherCandidate: null, MatcherBaseScore: null);

    private static AlignmentResult<Q> Result(
        IEnumerable<AlignedQuestion<Q>>? aligned = null,
        IEnumerable<Q>? removed = null,
        IEnumerable<MalformedKey>? malformed = null) =>
        new((aligned ?? []).ToList(), (removed ?? []).ToList(), (malformed ?? []).ToList());

    private static FindingEmitter Emitter(IExtensionCheck<Q> check, string? notApplicable = null) =>
        notApplicable is null
            ? new(new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors))
            : new(new Dictionary<string, FindingEvaluation>(), new FindingCatalogue(check.Descriptors), notApplicable);

    private static RequiredInputCellAnyValue<Q> AnyValue(bool withSelector) =>
        new(q => q.Value, _ => "Unit-A", "answer", "H",
            requestedDataSelector: withSelector ? q => q.RequestedType : null);

    // ── RequiredInputCellAnyValue (representative of the selector pattern) ──────

    [Fact]
    public void WithSelector_FindingCarriesRequestedType()
    {
        var check = AnyValue(withSelector: true);
        var f = check.Run(Result([Aq(new Q(7, Value: null, RequestedType: "Yes / No"))]), Emitter(check))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().Be("Yes / No");
    }

    [Fact]
    public void WithSelector_BlankRequestedType_StaysBlank()
    {
        var check = AnyValue(withSelector: true);
        var f = check.Run(Result([Aq(new Q(7, Value: null, RequestedType: null))]), Emitter(check))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().BeNull();
    }

    [Fact]
    public void WithoutSelector_FindingCarriesNotApplicable()
    {
        var check = AnyValue(withSelector: false);
        var f = check.Run(Result([Aq(new Q(7, Value: null, RequestedType: "Yes / No"))]), Emitter(check))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().Be("N/A");
    }

    [Fact]
    public void WithoutSelector_CustomEmitterText_IsUsed()
    {
        var check = AnyValue(withSelector: false);
        var f = check.Run(Result([Aq(new Q(7, Value: null, RequestedType: "Yes / No"))]), Emitter(check, "-"))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().Be("-");
    }

    // ── WithinYearStructureCheck: removed = template question, added = current ──

    [Fact]
    public void WithinYearStructure_Removed_ReadsTemplateQuestion_Added_ReadsCurrent()
    {
        var check = new WithinYearStructureCheck<Q>(_ => "Unit-A", "Q",
            requestedDataSelector: q => q.RequestedType);
        var removed = new Q(5, Value: null, RequestedType: "Template type", XrefId: "R1");
        var added   = new Q(9, Value: null, RequestedType: "Response type", XrefId: "A1");

        var findings = check.Run(
            Result([Aq(added, WithinYearJoin.AddedInResponse)], removed: [removed]),
            Emitter(check));

        findings.Should().HaveCount(2);
        findings.Single(f => f.CellAddresses == "Q5").RequestedData.Should().Be("Template type");
        findings.Single(f => f.CellAddresses == "Q9").RequestedData.Should().Be("Response type");
    }

    // ── ConditionalRequirement and FrozenConstraintCell take the selector too ───

    [Fact]
    public void ConditionalRequirement_WithSelector_FindingCarriesRequestedType()
    {
        var check = new ConditionalRequirement<Q>(
            q => q.Value, q => q.Trigger, _ => "Unit-A",
            "material-change-explanation", "M", "L", ["Yes"],
            requestedDataSelector: q => q.RequestedType);

        var f = check.Run(Result([Aq(new Q(4, Value: null, RequestedType: "Text", Trigger: "Yes"))]), Emitter(check))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().Be("Text");
    }

    [Fact]
    public void FrozenConstraint_WithSelector_FindingCarriesCurrentRequestedType()
    {
        // The DV type is carried in Value: the template says List, the response says WholeNumber.
        var check = new FrozenConstraintCell<Q>(
            q => q.Value, _ => null, _ => null, _ => null, _ => "Unit-A", "answer-dv", "H",
            requestedDataSelector: q => q.RequestedType);
        var template = new Q(3, Value: "List", RequestedType: "Template type");
        var current  = new Q(3, Value: "WholeNumber", RequestedType: "Response type");

        var f = check.Run(Result([Aq(current, template: template)]), Emitter(check))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().Be("Response type");
    }

    // ── checks never about one question ─────────────────────────────────────────

    [Fact]
    public void MalformedKey_CarriesEmitterText()
    {
        var check = new MalformedKeyCheck<Q>("Q");
        var f = check.Run(
                Result(malformed: [new MalformedKey(ValidationWorkbook.CurrentResponse, 6, null, MalformedKeyReason.Blank)]),
                Emitter(check, "not applicable"))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().Be("not applicable");
    }

    [Fact]
    public void ConfiguredTriggerInDvList_CarriesEmitterText()
    {
        var check = new ConfiguredTriggerInDvList<Q>(
            _ => ["Yes", "No"], "material-change-explanation", "L", ["Partly"]);
        var q = new Q(3, Value: null, RequestedType: "Yes / No");

        var f = check.Run(Result([Aq(q, template: q)]), Emitter(check))
            .Should().ContainSingle().Subject;

        f.RequestedData.Should().Be("N/A");
    }

    // ── RequestedDataText.Combine ────────────────────────────────────────────────

    [Theory]
    [InlineData("Yes / No", "Please explain", "Yes / No\nPlease explain")]
    [InlineData(null, "Please explain", "Please explain")]
    [InlineData("  ", "Please explain", "Please explain")]
    [InlineData(" Yes / No ", " Please explain ", "Yes / No\nPlease explain")]
    [InlineData("Yes / No", null, "Yes / No")]
    [InlineData(null, null, null)]
    public void Combine_JoinsNonBlankTrimmedPartsWithLineBreak(string? type, string? explanation, string? expected) =>
        RequestedDataText.Combine(type, explanation).Should().Be(expected);

    // ── RequestedDataParameter ───────────────────────────────────────────────────

    [Fact]
    public void Parameter_Absent_IsNA() =>
        RequestedDataParameter.Read(new Dictionary<string, string>()).Should().Be("N/A");

    [Fact]
    public void Parameter_Present_IsTrimmedValue() =>
        RequestedDataParameter.Read(new Dictionary<string, string>
        {
            [RequestedDataParameter.Key] = "  n. a.  ",
        }).Should().Be("n. a.");

    [Fact]
    public void Emitter_DefaultText_IsNA() =>
        new FindingEmitter(new Dictionary<string, FindingEvaluation>(), new FindingCatalogue([]))
            .RequestedDataNotApplicable.Should().Be("N/A");
}
