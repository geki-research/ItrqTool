using FluentAssertions;
using ItrqTool.Domain;
using ItrqTool.Domain.Validation;
using ItrqTool.Tasks.GeneralDataValidationV01;
using ItrqTool.Tasks.GeneralDataValidationV02;
using ItrqTool.Tasks.QuestionnaireValidation;
using ItrqTool.Tasks.QuestionnaireValidation.Alignment;
using ItrqTool.Tasks.QuestionnaireValidation.Findings;
using Xunit;

namespace ItrqTool.Tasks.Tests.GeneralDataValidationV02;

// Wiring tests for GdV02Profile.Build.
// Verifies:
//   1. Structural shape — extension count, flags, empty baseline/DvRoles.
//   2. Run-smoke (end-to-end) — three distinct findings (missing-input, constraint, deviation).
//   3. L section gate — only in-gate sections fire material-change required-input.
//   4. Gate-halt — malformed key halts with only gate findings; Halted == true.
//   5. v02 additions — the exact catalogue, Rule 1 (M required when L is a trigger), Rule 2 (the
//      triggers must be in L's template list), and the previous-workbook identity-gate column.
// Assertions: Check + CellAddress (+ CheckResult substring) for findings (lesson 112).
public sealed class GdV02ProfileTests
{
    // ── Config builder ───────────────────────────────────────────────────────────

    // materialChangeSections = the section names whose column L is a required input. The two declared
    // sections (G-CO row 3, G-ST row 10) get MaterialChangeRequired = membership in that set, so the
    // profile derives the same L-gate set the old flat MaterialChangeSections produced.
    private static GdV02Config MakeConfig(IReadOnlyList<string>? materialChangeSections = null)
    {
        var lset = (materialChangeSections ?? ["G-ST"]).ToHashSet(StringComparer.Ordinal);
        return new()
        {
            QuestionNumberColumn = "C", TextColumn = "D", GuidanceColumn = "E",
            RequestedTypeColumn = "F", PreviousAnswerColumn = "G", AnswerColumn = "H",
            RequestedExplanationColumn = "I", PreviousExplanationColumn = "J",
            CurrentExplanationColumn = "K", MaterialChangeColumn = "L",
            HowExplanationColumn = "M", ProvidedByColumn = "P", XrefIdColumn = "R",
            SheetName = "General Data",
            Sections =
            [
                new GdSectionSpec(3,  4,  9,  "G-CO", lset.Contains("G-CO")),
                new GdSectionSpec(10, 11, 43, "G-ST", lset.Contains("G-ST")),
            ],
            DeviationThreshold = 0.25,
            MaterialChangeExplanationTriggers = ["Yes"],
        };
    }

    // ── Answer / Question builders ────────────────────────────────────────────────

    private static GdV02Answer Ans(
        string? answerId, int anchorRow,
        string? answer = null, string? materialChange = null, string? providedBy = null,
        string? dvType = null, string? dvOp = null, string? dvFormula = null, string? dvFormula2 = null,
        string? howExplanation = null, IReadOnlyList<string>? materialChangeList = null) =>
        new(AnswerId: answerId, AnchorRow: anchorRow,
            PreviousAnswer: null, Answer: answer, MaterialChange: materialChange, HowExplanation: howExplanation,
            ProvidedBy: providedBy, Explanations: [],
            AnswerDvType: dvType, AnswerDvOperator: dvOp, AnswerDvFormula: dvFormula, AnswerDvFormula2: dvFormula2,
            MaterialChangeDvListValues: materialChangeList);

    private static GdV02Question Q(
        string xrefId, int row, IReadOnlyList<GdV02Answer> answers,
        string section = "G-CO", string origText = "orig", string qText = "What?") =>
        new(RowNumber: row, XrefId: xrefId, OriginalText: origText, QuestionText: qText,
            SectionName: section, QuestionNumber: "1", Answers: answers);

    private static GdV02ParseResult PR(params GdV02Question[] questions) =>
        new(questions.ToList(), [], []);

    private static GdV02ParseResult Empty() => new([], [], []);

    // ── Alignment via GdV02Aligner ────────────────────────────────────────────────

    private static AlignmentResult<GdV02Question> Align(
        GdV02ParseResult current,
        GdV02ParseResult? template = null,
        GdV02ParseResult? previous = null) =>
        GdV02Aligner.Align(current, template ?? Empty(), previous ?? Empty());

    // ── RunFromAlignedGated helper ────────────────────────────────────────────────

    private static ValidationRunResult Run(
        AlignmentResult<GdV02Question> alignment, GdV02Config config) =>
        ValidationPipeline.RunFromAlignedGated(
            alignment,
            GdV02Profile.Build(config, "Q"),
            new Dictionary<string, FindingEvaluation>(StringComparer.Ordinal),
            new List<TaskMessage>(),
            CancellationToken.None);

    // ─────────────────────────────────────────────────────────────────────────────
    // Test 1 — Structural shape
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Build_StructuralShape()
    {
        var config = MakeConfig();
        var profile = GdV02Profile.Build(config, "Q");

        // Cardinality guard — v01's 10, plus Rule 1 and Rule 2.
        profile.Extensions.Should().HaveCount(13);
        profile.HaltOnMalformedKeys.Should().BeTrue();
        profile.IdentityGateCheck.Should().NotBeNull();
        // BaselineDescriptors carries ONLY the section-header gate descriptor (registered so the
        // catalogue knows the id / SeverityOverrides can target it); RunBaseline is still a no-op stub.
        profile.BaselineDescriptors.Should().ContainSingle()
            .Which.Id.Should().Be(GdSectionHeaderGate.MismatchId);
        profile.DvRoles.Should().BeEmpty();

        // RunBaseline must be the identity stub (always returns empty).
        var alignment = Align(Empty());
        var allDescriptors = profile.BaselineDescriptors
            .Concat(profile.Extensions.SelectMany(e => e.Descriptors))
            .Concat(profile.IdentityGateCheck?.Descriptors ?? []);
        var emitter = new FindingEmitter(
            new Dictionary<string, FindingEvaluation>(StringComparer.Ordinal),
            new FindingCatalogue(allDescriptors));
        profile.RunBaseline(alignment, emitter).Should().BeEmpty();
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Test 2 — Run-smoke: three distinct findings (wiring end-to-end)
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void RunSmoke_ThreeDistinctFindingsFire()
    {
        // G-ST in MaterialChangeSections; all questions in G-CO so L gate never fires.
        var config = MakeConfig(["G-ST"]);

        // Q1 — blank H answer → input-cell.answer.missing at H10.
        var curQ1 = Q("Q1", 10, [Ans("A-01", 10, answer: null, providedBy: "Unit-A",
                                     dvType: "WholeNumber")]);
        var tplQ1 = Q("Q1", 11, [Ans("A-01", 11, dvType: "WholeNumber")]);

        // Q2 — DV operator changed (between→greaterThan) → constraint.answer-dv.validation-rule-changed at H20.
        //   Current DV: WholeNumber/greaterThan/>0. Template DV: WholeNumber/between/1–10.
        //   Value "200" conforms to greaterThan 0 → no conformance finding; only constraint fires.
        var curQ2 = Q("Q2", 20,
            [Ans("A-01", 20, answer: "200", dvType: "WholeNumber", dvOp: "greaterThan", dvFormula: "0")],
            origText: "How?", qText: "How?");
        var tplQ2 = Q("Q2", 21,
            [Ans("A-01", 21, dvType: "WholeNumber", dvOp: "between", dvFormula: "1", dvFormula2: "10")],
            origText: "How?", qText: "How?");

        // Q3 — numeric deviation 100→200 (100 % > 25 % threshold), CrossYear=Agree → cross-year.answer-deviation at H30.
        var curQ3 = Q("Q3", 30,
            [Ans("A-01", 30, answer: "200", dvType: "WholeNumber")],
            origText: "Rate?", qText: "Rate?");
        var tplQ3 = Q("Q3", 31,
            [Ans("A-01", 31, dvType: "WholeNumber")],
            origText: "Rate?", qText: "Rate?");
        var prevQ3 = Q("Q3", 32,
            [Ans("A-01", 32, answer: "100", dvType: "WholeNumber")],
            origText: "Rate?", qText: "Rate?");

        var alignment = Align(
            PR(curQ1, curQ2, curQ3),
            PR(tplQ1, tplQ2, tplQ3),
            PR(prevQ3));

        var result = Run(alignment, config);

        // These ported fixtures carry no template L list, so Rule 2 also reports the L vocabulary as
        // unresolvable; the v01-parity assertions below are deliberately subset (Contains) assertions.
        result.Halted.Should().BeFalse();

        result.Findings.Should().Contain(f =>
            f.Check == ValidationCheck.MissingResponse && f.CellAddresses == "H10",
            "blank H answer at row 10 must fire input-cell.answer.missing");

        result.Findings.Should().Contain(f =>
            f.Check == ValidationCheck.FrozenConstraint && f.CellAddresses == "H20",
            "changed DV operator at row 20 must fire constraint.answer-dv.validation-rule-changed");

        result.Findings.Should().Contain(f =>
            f.Check == ValidationCheck.Deviation && f.CellAddresses == "H30",
            "numeric deviation at row 30 must fire cross-year.answer-deviation");
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Test 3 — L section gate: out-of-gate vs in-gate behaviour
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void LGate_OutOfGateSection_DoesNotFire()
    {
        var config = MakeConfig(["G-ST"]);  // G-CO is NOT in gate

        var cur = Q("Q1", 10, [Ans("A-01", 10, answer: "Yes", materialChange: null)],
            section: "G-CO");
        var tpl = Q("Q1", 11, [Ans("A-01", 11)]);

        var result = Run(Align(PR(cur), PR(tpl), Empty()), config);

        result.Findings.Should().NotContain(f =>
            f.Check == ValidationCheck.MissingResponse && f.CellAddresses == "L10",
            "out-of-gate section G-CO must not fire input-cell.material-change.missing");
    }

    [Fact]
    public void LGate_InGateSection_Fires()
    {
        var config = MakeConfig(["G-ST"]);  // G-ST IS in gate

        var cur = Q("Q1", 10, [Ans("A-01", 10, answer: "Yes", materialChange: null, providedBy: "Unit-A")],
            section: "G-ST", origText: "Q1", qText: "Q1");
        var tpl = Q("Q1", 11, [Ans("A-01", 11)],
            origText: "Q1", qText: "Q1");

        var result = Run(Align(PR(cur), PR(tpl), Empty()), config);

        result.Findings.Should().Contain(f =>
            f.Check == ValidationCheck.MissingResponse && f.CellAddresses == "L10",
            "in-gate section G-ST with blank L must fire input-cell.material-change.missing");
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Test 4 — Gate-halt: malformed key halts the pipeline
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void GateHalt_MalformedKey_HaltsWithGateFindingsOnly()
    {
        var config = MakeConfig();

        // A parse result with no questions but one malformed (blank XrefId) entry.
        var malformedParse = new GdV02ParseResult(
            [],
            [new GdMalformedXref(5, null, GdMalformedXrefReason.Blank)],
            []);

        var alignment = Align(malformedParse, Empty(), Empty());

        alignment.MalformedKeys.Should().HaveCount(1, "one malformed entry must be in the alignment");

        var result = Run(alignment, config);

        result.Halted.Should().BeTrue();
        result.Findings.Should().NotBeEmpty("gate must emit at least one finding for the malformed key");
        result.Findings.Should().OnlyContain(f => f.Check == ValidationCheck.Structure,
            "gate-halted run must emit only gate findings (structure.xrefid-empty-or-duplicated)");
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Test 5 — v02 additions
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Catalogue_IsExactlyTheTwentyOneV02Ids()
    {
        var profile = GdV02Profile.Build(MakeConfig(), "Q");

        var ids = profile.BaselineDescriptors
            .Concat(profile.Extensions.SelectMany(e => e.Descriptors))
            .Concat(profile.IdentityGateCheck!.Descriptors)
            .Select(d => d.Id)
            .ToList();

        ids.Should().OnlyHaveUniqueItems();
        ids.Should().BeEquivalentTo(
        [
            "structure.section-header-mismatch",
            "structure.xrefid-empty-or-duplicated",
            "input-cell.answer.missing",
            "input-cell.material-change.missing",
            "input-cell.answer.not-conformant",
            "input-cell.answer.dv-vocabulary-unresolvable",
            "input-cell.material-change.not-conformant",
            "input-cell.material-change.dv-vocabulary-unresolvable",
            "constraint.answer-dv.validation-rule-changed",
            "constraint.material-change-dv.validation-rule-changed",
            "cross-year.answer-deviation",
            "input-cell.explanation.incomplete",
            "structure.question-removed",
            "structure.question-added",
            "structure.question-row-shifted",
            "structure.answer-removed",
            "structure.answer-added",
            "static-cell.reference-text-altered",
            "input-cell.material-change-explanation.conditionally-required-missing",
            "config.material-change-explanation.trigger-not-in-dv-list",
            "config.material-change-explanation.dv-list-unresolvable",
        ]);
        ids.Should().NotContain("cross-year.same-xrefid-text-diverged");
    }

    [Fact]
    public void Rule1_LIsTriggerAndMBlank_FiresConditionalRequirementAtM()
    {
        var config = MakeConfig(["G-ST"]);
        var cur = Q("Q1", 10, [Ans("A-01", 10, answer: "1", materialChange: "Yes", providedBy: "Unit-A")],
            section: "G-ST");
        var tpl = Q("Q1", 11, [Ans("A-01", 11, materialChangeList: ["No", "Yes"])], section: "G-ST");

        var result = Run(Align(PR(cur), PR(tpl), Empty()), config);

        result.Findings.Should().ContainSingle(f => f.Check == ValidationCheck.ConditionalRequirement)
            .Which.CellAddresses.Should().Be("M10");
        result.Findings.Should().NotContain(f => f.Check == ValidationCheck.ConfigConsistency,
            "the trigger 'Yes' is in the template L list");
    }

    [Fact]
    public void Rule1_MFilled_DoesNotFire()
    {
        var config = MakeConfig(["G-ST"]);
        var cur = Q("Q1", 10, [Ans("A-01", 10, answer: "1", materialChange: "Yes", howExplanation: "Redefined")],
            section: "G-ST");
        var tpl = Q("Q1", 11, [Ans("A-01", 11, materialChangeList: ["No", "Yes"])], section: "G-ST");

        var result = Run(Align(PR(cur), PR(tpl), Empty()), config);

        result.Findings.Should().NotContain(f => f.Check == ValidationCheck.ConditionalRequirement);
    }

    [Fact]
    public void Rule2_TriggerMissingFromTemplateList_FiresFatalAtL()
    {
        var config = MakeConfig(["G-ST"]);
        var cur = Q("Q1", 10, [Ans("A-01", 10, answer: "1", materialChange: "No")], section: "G-ST");
        var tpl = Q("Q1", 11, [Ans("A-01", 11, materialChangeList: ["No", "Maybe"])], section: "G-ST");

        var result = Run(Align(PR(cur), PR(tpl), Empty()), config);

        var finding = result.Findings.Should().ContainSingle(f => f.Check == ValidationCheck.ConfigConsistency).Subject;
        finding.CellAddresses.Should().Be("L");
        finding.Evaluation.Should().Be(FindingEvaluation.Fatal);
        finding.CheckResult.Should().Contain("'Yes'");
    }

    [Fact]
    public void Rule2_TemplateListUnresolvable_FiresFatalAtL()
    {
        var config = MakeConfig(["G-ST"]);
        var cur = Q("Q1", 10, [Ans("A-01", 10, answer: "1", materialChange: "No")], section: "G-ST");
        var tpl = Q("Q1", 11, [Ans("A-01", 11)], section: "G-ST");   // no resolved L list anywhere

        var result = Run(Align(PR(cur), PR(tpl), Empty()), config);

        result.Findings.Should().ContainSingle(f => f.Check == ValidationCheck.ConfigConsistency)
            .Which.CheckResult.Should().Contain("could not be resolved");
    }

    [Fact]
    public void Rule2_VocabularyComesFromLSectionsOnly_FirstAnswerWithoutListIsSkipped()
    {
        // G-CO (no L requirement) carries a DIFFERENT list on L that must be ignored; the G-ST question's
        // first answer has no list, its second answer carries the real vocabulary.
        var config = MakeConfig(["G-ST"]);
        var curCo = Q("Q0", 4,  [Ans("A-01", 4, answer: "1")], section: "G-CO");
        var tplCo = Q("Q0", 4,  [Ans("A-01", 4, materialChangeList: ["N/A"])], section: "G-CO");
        var curSt = Q("Q1", 11, [Ans("A-01", 11, answer: "1", materialChange: "No"),
                                 Ans("A-02", 12, answer: "1", materialChange: "No")], section: "G-ST");
        var tplSt = Q("Q1", 11, [Ans("A-01", 11),
                                 Ans("A-02", 12, materialChangeList: ["No", "Yes"])], section: "G-ST");

        var result = Run(Align(PR(curCo, curSt), PR(tplCo, tplSt), Empty()), config);

        result.Findings.Should().NotContain(f => f.Check == ValidationCheck.ConfigConsistency);
    }

    [Fact]
    public void GateHalt_MalformedKeyInPrevious_AddressedAtPreviousColumn()
    {
        var config = MakeConfig();
        var malformedPrevious = new GdV02ParseResult(
            [], [new GdMalformedXref(7, "dup", GdMalformedXrefReason.Duplicate)], []);

        var result = Run(Align(Empty(), Empty(), malformedPrevious), config);

        result.Halted.Should().BeTrue();
        result.Findings.Should().ContainSingle()
            .Which.CellAddresses.Should().Be("Q7");
    }
}
