using FluentAssertions;
using Xunit;
using ItrqTool.Tasks.GeneralDataDiff;
using ItrqTool.Tasks.RiskLevelQuestionDiff;
using ItrqTool.Tasks.Shared;
using ClqEngine = ItrqTool.Tasks.ControlLevelQuestionDiff.QuestionDiffEngine;
using ClqQuestion = ItrqTool.Tasks.ControlLevelQuestionDiff.AuditQuestion;
using RlqEngine = ItrqTool.Tasks.RiskLevelQuestionDiff.QuestionDiffEngine;

namespace ItrqTool.Tasks.Tests;

/// <summary>Changes the three question diffs once missed: who is paired with whom, and what counts as a change.</summary>
public sealed class QuestionDiffCompletenessTests
{
    private const string Permanent =
        "Of which, number of employees (with individual permanent contract - FTEs) performing IT related tasks";
    private const string FixedTerm =
        "Of which, number of employees (with individual fixed-term contract - FTEs) performing IT related tasks";

    private static GeneralDataQuestion Gd(string text, string section, string? number, int row, params DiffCell[] further) =>
        new(section, text, number, row, [number ?? ""], [], [], further);

    private static RiskLevelQuestion Rlq(string text, string section, string? number, int row) =>
        new(section, text, "", number, row, []);

    private static ClqQuestion Clq(string original, string chapter, string section, int row) =>
        new(chapter, section, ClqQuestion.StripPrefix(original), original, ClqQuestion.ExtractNumber(original), row, []);

    [Fact]
    public void Gd_RemovedQuestionAndRenumberedSuccessor_TheRemovedOneIsReported()
    {
        // 7a (permanent contract) is dropped; 7b (fixed-term) keeps its text and becomes 7a.
        var result = GeneralDataDiffEngine.Diff(
            [
                Gd("Total number of employees within the group", "Staff", "7", 11),
                Gd(Permanent, "Staff", "7a", 13),
                Gd(FixedTerm, "Staff", "7b", 15),
            ],
            [
                Gd("Total number of employees within the group", "Staff", "7", 11),
                Gd(FixedTerm, "Staff", "7a", 13),
            ]);

        result.Removed.Should().ContainSingle().Which.Question.QuestionText.Should().Be(Permanent);
    }

    [Fact]
    public void Rlq_SameTextInTwoSections_TheRemovedOneIsReported()
    {
        const string text = "How many critical audit findings have not been remediated for more than one year?";

        var result = RlqEngine.Diff(
            [Rlq(text, "IT security risk", "9", 21), Rlq(text, "IT change risk", "24", 57)],
            [Rlq(text, "IT change risk", "24", 57)]);

        result.Removed.Should().ContainSingle().Which.Question.SectionName.Should().Be("IT security risk");
        result.Unchanged.Should().ContainSingle();
    }

    [Fact]
    public void Clq_QuestionMovedToAnotherChapterAndSection_IsFlagged()
    {
        const string text = "1.1) Are access rights reviewed at least once a year?";
        const string stays = "1.2) Is there a policy for mobile devices?";

        var result = ClqEngine.Diff(
            [Clq(text, "Security", "Access", 102), Clq(stays, "Security", "Access", 103), Clq("2.1) Are backups tested?", "Operations", "Data", 140)],
            [Clq(stays, "Security", "Access", 103), Clq("2.1) Are backups tested?", "Operations", "Data", 140), Clq(text, "Operations", "Data", 141)]);

        var moved = result.Changed.Should().ContainSingle().Subject;
        moved.SectionChanged.Should().BeTrue();
        moved.ChapterChanged.Should().BeTrue();
        moved.TextChanged.Should().BeFalse();
        result.RenamedSections.Should().BeEmpty();
        result.RenamedChapters.Should().BeEmpty();
    }

    [Fact]
    public void Clq_RenamedSection_IsReportedOnce_ItsQuestionsStayUnchanged()
    {
        ClqQuestion[] Questions(string section) =>
            [Clq("1.1) Are access rights reviewed?", "Ch", section, 5), Clq("1.2) Are backups tested?", "Ch", section, 6)];

        var result = ClqEngine.Diff(Questions("IT change risk"), Questions("ICT project risk"));

        result.RenamedSections.Should().Equal(new HeaderRename("IT change risk", "ICT project risk", 2));
        result.Unchanged.Should().HaveCount(2);
    }

    [Fact]
    public void Gd_QuestionMovedToAnotherSection_IsFlagged()
        => GeneralDataDiffEngine.Diff(
                [Gd("Total IT expenses (in EUR)", "Financials", "17", 45), Gd("How many data centres?", "Financials", "18", 46)],
                [Gd("How many data centres?", "Financials", "18", 46), Gd("Total IT expenses (in EUR)", "IT Environment", "17", 93)])
            .Changed.Should().ContainSingle().Which.SectionChanged.Should().BeTrue();

    [Theory]
    [InlineData("1.1) Are all MAJOR incidents reported?", "1.1) Are all major incidents reported?")]
    [InlineData("1.1) Is it risk assessed yearly?", "1.1) Is it  risk assessed yearly?")]
    [InlineData("1.1) Is it risk assessed yearly?", "1.1) Is it risk assessed yearly? ")]
    [InlineData("1.1) Is it risk assessed yearly?", "1.1 Is it risk assessed yearly?")]
    public void Clq_CaseSpacingAndNumberStyle_AreTextChanges(string oldText, string newText)
    {
        var changed = ClqEngine.Diff([Clq(oldText, "C", "S", 4)], [Clq(newText, "C", "S", 4)]).Changed
            .Should().ContainSingle().Subject;

        changed.TextChanged.Should().BeTrue();
        changed.NumberChanged.Should().BeFalse();
    }

    [Fact]
    public void LineBreakStyle_IsNoChange()
        => ClqEngine.Diff([Clq("1.1) First\r\nsecond", "C", "S", 4)], [Clq("1.1) First\nsecond", "C", "S", 4)])
            .Unchanged.Should().ContainSingle();

    [Theory]
    [InlineData(DiffCells.Number, "B", "18b", "18c")]
    [InlineData(DiffCells.QuestionText, "C", "", "of which: cloud")]
    public void Gd_NumberAndTextOfAFurtherRow_AreCompared(string role, string column, string before, string after)
    {
        GeneralDataQuestion Question(string text) =>
            Gd("IT expenses (in EUR)", "Financials", "18", 49, new DiffCell(role, 1, column, 50, text, CellRules.None));

        var change = GeneralDataDiffEngine.Diff([Question(before)], [Question(after)])
            .Changed.Should().ContainSingle().Which.OtherCellChanges.Should().ContainSingle().Subject;

        change.Role.Should().Be(role);
        change.New!.Address.Should().Be($"{column}50");
    }
}
