using System.IO;
using FluentAssertions;
using Xunit;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.QuestionnaireStructure;
using static ItrqTool.Integration.Tests.IdentityCheck.IdentityTemplateFixture;

namespace ItrqTool.Integration.Tests.IdentityCheck;

/// <summary>
/// Exact-set tests of the three identity check tasks over real workbooks laid out by the shipped structure
/// files, through the production object graph (real reader, real header gate, real writer). Each test
/// perturbs a copy of last year's template and asserts exactly the flagged ids, in report order.
/// </summary>
public sealed class IdentityCheckPerturbationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-identity-it", Guid.NewGuid().ToString("N"));

    public IdentityCheckPerturbationTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Path_(string name) => Path.Combine(_dir, name);

    private static List<FixtureQuestion> SwapIds(List<FixtureQuestion> qs, int rowA, int rowB)
    {
        var a = qs.Single(q => q.Row == rowA);
        var b = qs.Single(q => q.Row == rowB);
        return qs.Select(q => q.Row == rowA ? q with { Id = b.Id } : q.Row == rowB ? q with { Id = a.Id } : q).ToList();
    }

    private static List<FixtureQuestion> Edit(List<FixtureQuestion> qs, int row, Func<FixtureQuestion, FixtureQuestion> edit) =>
        qs.Select(q => q.Row == row ? edit(q) : q).ToList();

    // ── CLQ ──

    [Fact]
    public async Task Clq_V02ToV01_ExactlyTheSeededFindings()
    {
        var v01 = ClqStructureLoader.Load(StructureJson("clq-v01.json"));
        var v02 = ClqStructureLoader.Load(StructureJson("clq-v02.json"));
        var previous = ClqQuestions(v02);
        var current = previous;
        current = Edit(current, 6, q => q with { Wording = q.Wording + " Annually." });   // reworded
        current = SwapIds(current, 7, 8);                                                  // swapped ids
        current = Edit(current, 9, q => q with { Id = "C-NEW-009" });                      // renumbered
        current = Edit(current, 10, q => q with { Id = "c-010" });                         // mistyped
        current = Edit(current, 11, q => q with { Wording = Wording(9999) });              // reused id
        WriteClq(Path_("current.xlsx"), v01, current);
        WriteClq(Path_("previous.xlsx"), v02, previous);

        var o = await RunAsync("ControlLevelQuestionIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "clq-v01.json", "clq-v02.json", _dir);

        o.Result.Succeeded.Should().BeTrue(string.Join("; ", o.Result.Messages.Select(m => m.Text)));
        o.Report!.StructureProblems.Should().BeEmpty();
        Flagged(o.Report).Should().Equal(
            ("question", null, "C-008", "conflict"),
            ("question", null, "C-007", "conflict"),
            ("question", null, "C-NEW-009", "new-id-lookalike"),
            ("question", null, "c-010", "new-id-lookalike"),
            ("question", null, "C-011", "wording-changed"),
            ("question", null, "C-006", "wording-changed"));
        o.Report.Entries.Single(e => e.Current.Id == "c-010").Notes.Should().Contain(n => n.Contains("typing error"));
        o.Report.Entries.Single(e => e.Current.Id == "C-011").Notes.Should().Contain(n => n.StartsWith("Very different wording"));
        o.Report.Retired.Select(r => (r.Previous.Id, string.Join(",", r.ClaimedBy)))
            .Should().BeEquivalentTo(new[] { ("C-009", "C-NEW-009"), ("C-010", "c-010") });
        o.Report.Entries.Count(e => e.Kind == "unchanged").Should().Be(previous.Count - 6);
        o.Report.Unusable.Should().BeEmpty();
    }

    [Fact]
    public async Task Clq_UnchangedQuestions_AcrossVersions_GiveNoFinding()
    {
        var v01 = ClqStructureLoader.Load(StructureJson("clq-v01.json"));
        var v02 = ClqStructureLoader.Load(StructureJson("clq-v02.json"));
        WriteClq(Path_("current.xlsx"), v01, ClqQuestions(v01));
        WriteClq(Path_("previous.xlsx"), v02, ClqQuestions(v02));

        var o = await RunAsync("ControlLevelQuestionIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "clq-v01.json", "clq-v02.json", _dir);

        o.Report!.StructureProblems.Should().BeEmpty();
        o.Report.Entries.Should().OnlyContain(e => e.Kind == "unchanged");
        o.Report.Entries.Should().HaveCount(ClqQuestions(v01).Count);
    }

    [Fact]
    public async Task Clq_WrongVersionFile_IsAHeaderProblem_AndTheComparisonRuns()
    {
        var v01 = ClqStructureLoader.Load(StructureJson("clq-v01.json"));
        WriteClq(Path_("current.xlsx"), v01, ClqQuestions(v01));
        WriteClq(Path_("previous.xlsx"), v01, ClqQuestions(v01));

        // The previous workbook is v01, but it is described as v02: headers K/N/O differ, and the ids are read
        // from column O, which is empty.
        var o = await RunAsync("ControlLevelQuestionIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "clq-v01.json", "clq-v02.json", _dir);

        o.Result.Succeeded.Should().BeFalse();
        o.Result.Messages.Should().Contain(m => m.Text.StartsWith("No question with an id was found in last year's template"));
    }

    // ── RLQ ──

    [Fact]
    public async Task Rlq_V01ToV02_ExactlyTheSeededFindings()
    {
        var v01 = RlqStructureLoader.Load(StructureJson("rlq-v01.json"));
        var v02 = RlqStructureLoader.Load(StructureJson("rlq-v02.json"));
        var previous = RlqQuestions(v01);
        var current = SwapIds(previous, 4, 5);
        current = Edit(current, 23, q => q with { Wording = q.Wording.Replace("(item", "(element") });
        WriteRlq(Path_("current.xlsx"), v02, current);
        WriteRlq(Path_("previous.xlsx"), v01, previous);

        var o = await RunAsync("RiskLevelQuestionIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "rlq-v02.json", "rlq-v01.json", _dir);

        o.Report!.StructureProblems.Should().BeEmpty();
        Flagged(o.Report).Should().Equal(
            ("question", null, "R-005", "conflict"),
            ("question", null, "R-004", "conflict"),
            ("question", null, "R-023", "wording-changed"));
    }

    // Two questions in adjacent rows carry one id: neither can be compared, and the report says so.
    [Fact]
    public async Task Rlq_AdjacentQuestionsWithOneId_AreReportedAsUnusable()
    {
        var v01 = RlqStructureLoader.Load(StructureJson("rlq-v01.json"));
        var v02 = RlqStructureLoader.Load(StructureJson("rlq-v02.json"));
        var previous = RlqQuestions(v01);
        WriteRlq(Path_("current.xlsx"), v02, Edit(previous, 5, q => q with { Id = "R-004" }));
        WriteRlq(Path_("previous.xlsx"), v01, previous);

        var o = await RunAsync("RiskLevelQuestionIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "rlq-v02.json", "rlq-v01.json", _dir);

        o.Report!.Unusable.Select(u => u.Row).Should().Equal(4, 5);
    }

    [Fact]
    public async Task RlqEd_V01ToV02_RenumberedId()
    {
        var v01 = RlqStructureLoader.Load(StructureJson("rlq-ed-v01.json"));
        var v02 = RlqStructureLoader.Load(StructureJson("rlq-ed-v02.json"));
        var previous = RlqQuestions(v01);
        var current = Edit(previous, 60, q => q with { Id = "R-DT-01" });
        WriteRlq(Path_("current.xlsx"), v02, current);
        WriteRlq(Path_("previous.xlsx"), v01, previous);

        var o = await RunAsync("RiskLevelQuestionIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "rlq-ed-v02.json", "rlq-ed-v01.json", _dir);

        o.Report!.StructureProblems.Should().BeEmpty();
        o.Report.CurrentStructure.Should().Be("rlq-ed v02");
        Flagged(o.Report).Should().Equal(("question", null, "R-DT-01", "new-id-lookalike"));
    }

    // ── GD ──

    [Fact]
    public async Task Gd_V01ToV02_QuestionAndAnswerFindings()
    {
        var v01 = GdStructureLoader.Load(StructureJson("gd-v01.json"), "v01");
        var v02 = GdStructureLoader.Load(StructureJson("gd-v02.json"), "v02");
        // Rows 11 and 13 share one question text (as GD often does); only their answers tell them apart.
        var previous = Edit(GdQuestions(v01), 13, q => q with { Wording = Wording(11) });
        var current = SwapIds(previous, 11, 13);                                             // swapped question ids
        current = Edit(current, 15, q => q with                                              // swapped answer ids
        {
            Answers = [q.Answers![0] with { AnswerId = "A-02" }, q.Answers[1] with { AnswerId = "A-01" }],
        });
        current = Edit(current, 17, q => q with                                              // answer reworded
        {
            Answers = [q.Answers![0] with { Type = q.Answers[0].Type + " In EUR." }, q.Answers[1]],
        });
        current = Edit(current, 19, q => q with { Wording = q.Wording + " As of 31 December." }); // question reworded
        WriteGd(Path_("current.xlsx"), v02, current);
        WriteGd(Path_("previous.xlsx"), v01, previous);

        var o = await RunAsync("GeneralDataIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "gd-v02.json", "gd-v01.json", _dir);

        o.Result.Succeeded.Should().BeTrue(string.Join("; ", o.Result.Messages.Select(m => m.Text)));
        o.Report!.StructureProblems.Should().BeEmpty();
        Flagged(o.Report).Should().Equal(
            ("question", null, "G-013", "conflict"),
            ("question", null, "G-011", "conflict"),
            ("answer", "G-015", "A-02", "conflict"),
            ("answer", "G-015", "A-01", "conflict"),
            ("question", null, "G-019", "wording-changed"),     // wording changes: biggest change first
            ("answer", "G-017", "A-01", "wording-changed"));
    }

    [Fact]
    public async Task Gd_SameVersion_Unchanged_GivesNoFinding()
    {
        var v01 = GdStructureLoader.Load(StructureJson("gd-v01.json"), "v01");
        WriteGd(Path_("current.xlsx"), v01, GdQuestions(v01));
        WriteGd(Path_("previous.xlsx"), v01, GdQuestions(v01));

        var o = await RunAsync("GeneralDataIdentityCheck", Path_("current.xlsx"), Path_("previous.xlsx"),
            "gd-v01.json", "gd-v01.json", _dir);

        o.Report!.StructureProblems.Should().BeEmpty();
        o.Report.Entries.Should().OnlyContain(e => e.Kind == "unchanged");
        o.Report.Entries.Count(e => e.Level == "answer").Should().Be(2 * GdQuestions(v01).Count);
    }
}
