using FluentAssertions;
using ItrqTool.Tasks.IdentityCheck;
using Xunit;

namespace ItrqTool.Tasks.Tests.IdentityCheck;

public sealed class IdentityCheckEngineTests
{
    private static int _row = 10;

    private static IdentityItem Q(string? id, string wording, string? number = null, string section = "S", string? matchText = null) =>
        new(id, _row++, number, section, wording, matchText ?? wording);

    // Clearly different wordings (pairwise similarity far below 0.80).
    private const string Backup = "Backups of critical systems are tested at least once a year.";
    private const string Access = "Privileged access rights are reviewed every quarter by the owner.";
    private const string Vendor = "Each outsourcing contract names an exit strategy and a fallback.";
    private const string Patch  = "Security patches are installed within thirty days of release.";

    private static IdentityMatch Single(IdentityCheckResult r, string id) =>
        r.Matches.Single(m => m.Current.Id == id);

    [Fact]
    public void SameIdAndIdenticalWording_IsUnchanged_AndNothingIsFlagged()
    {
        var r = IdentityCheckEngine.Compare([Q("A", Backup), Q("B", Access)], [Q("A", Backup), Q("B", Access)]);

        r.Matches.Should().OnlyContain(m => m.Status == IdentityStatus.Unchanged && !m.Flagged && m.SameIdScore == 1.0);
        r.Retired.Should().BeEmpty();
        r.Unusable.Should().BeEmpty();
    }

    [Fact]
    public void SameIdAndAnyWordingDifference_IsWordingChanged_WithTheSimilarity()
    {
        var reworded = Backup.Replace("once a year", "twice a year");

        var r = IdentityCheckEngine.Compare([Q("A", reworded)], [Q("A", Backup)]);

        var m = Single(r, "A");
        m.Status.Should().Be(IdentityStatus.WordingChanged);
        m.Flagged.Should().BeTrue();
        m.SameId!.Wording.Should().Be(Backup);
        m.SameIdScore.Should().BeInRange(0.9, 0.99);
        m.OnlySpacingOrCase.Should().BeFalse();
    }

    [Fact]
    public void SpacingOrCaseOnlyDifference_IsStillFlagged_AndTagged()
    {
        var r = IdentityCheckEngine.Compare([Q("A", "backups  of critical systems are tested at least once a year. ")], [Q("A", Backup)]);

        var m = Single(r, "A");
        m.Status.Should().Be(IdentityStatus.WordingChanged);
        m.OnlySpacingOrCase.Should().BeTrue();
        m.SameIdScore.Should().Be(1.0);
    }

    [Fact]
    public void ReusedId_WhoseNewWordingIsARetiredQuestion_IsConflict()
    {
        // Id A now carries B's wording; B's id is gone. Key and wording point to different questions.
        var r = IdentityCheckEngine.Compare([Q("A", Access)], [Q("A", Backup), Q("B", Access)]);

        var m = Single(r, "A");
        m.Status.Should().Be(IdentityStatus.Conflict);
        m.SameId!.Wording.Should().Be(Backup);
        m.Candidates.Should().ContainSingle().Which.Id.Should().Be("B");
        m.CandidateScore.Should().Be(1.0);
        m.Swapped.Should().BeFalse();
        r.Retired.Should().ContainSingle().Which.Should().BeEquivalentTo(new { ClaimedBy = new[] { "A" } });
    }

    [Fact]
    public void SwappedIds_AreTwoConflicts_MarkedSwapped()
    {
        var r = IdentityCheckEngine.Compare(
            [Q("A", Access), Q("B", Backup), Q("C", Vendor)],
            [Q("A", Backup), Q("B", Access), Q("C", Vendor)]);

        Single(r, "A").Should().BeEquivalentTo(new { Status = IdentityStatus.Conflict, Swapped = true });
        Single(r, "B").Should().BeEquivalentTo(new { Status = IdentityStatus.Conflict, Swapped = true });
        Single(r, "A").Candidates.Single().Id.Should().Be("B");
        Single(r, "C").Status.Should().Be(IdentityStatus.Unchanged);
    }

    [Fact]
    public void ReusedId_WithAnUnrelatedNewQuestion_IsWordingChanged()
    {
        var r = IdentityCheckEngine.Compare([Q("A", Patch)], [Q("A", Backup)]);

        var m = Single(r, "A");
        m.Status.Should().Be(IdentityStatus.WordingChanged);
        m.SameIdScore.Should().BeLessThan(0.5);
        m.Candidates.Should().BeEmpty();
    }

    [Fact]
    public void ConflictNeedsTheOtherQuestionToFitBetterThanTheIdsOwn()
    {
        // A's wording drifted a little; retired B is similar enough (>= 0.80) but A's own previous is closer.
        var prevA = "Backups of critical systems are tested at least once a year by IT.";
        var prevB = "Backups of critical systems are tested at least once a month.";
        var curA  = "Backups of critical systems are tested at least once a year by ops.";

        var r = IdentityCheckEngine.Compare([Q("A", curA)], [Q("A", prevA), Q("B", prevB)]);

        Single(r, "A").Status.Should().Be(IdentityStatus.WordingChanged);
    }

    [Fact]
    public void RenumberedId_IsNewIdLookalike_AndTheRetiredIdIsClaimed()
    {
        var r = IdentityCheckEngine.Compare([Q("A", Backup), Q("B2", Access)], [Q("A", Backup), Q("B", Access)]);

        var m = Single(r, "B2");
        m.Status.Should().Be(IdentityStatus.NewIdLookalike);
        m.Candidates.Single().Id.Should().Be("B");
        m.IdsDifferOnlyInSpacingOrCase.Should().BeFalse();
        r.Retired.Single().Should().BeEquivalentTo(new { ClaimedBy = new[] { "B2" } });
        r.Retired.Single().Previous.Id.Should().Be("B");
    }

    [Fact]
    public void MistypedId_DifferingOnlyInSpacingOrCase_IsTagged()
    {
        var r = IdentityCheckEngine.Compare([Q("c-sy-01 ", Backup)], [Q("C-SY-01", Backup)]);

        var m = Single(r, "c-sy-01 ");
        m.Status.Should().Be(IdentityStatus.NewIdLookalike);
        m.IdsDifferOnlyInSpacingOrCase.Should().BeTrue();
    }

    [Fact]
    public void SettledQuestion_IsNeverOfferedAsALookalike()
    {
        // A continues with identical wording, so a new id with the same wording is a new question (a split or
        // duplicate), not a renumbering of A. It is listed with A as the closest previous question.
        var r = IdentityCheckEngine.Compare([Q("A", Backup), Q("N", Backup)], [Q("A", Backup)]);

        var m = Single(r, "N");
        m.Status.Should().Be(IdentityStatus.NewId);
        m.Flagged.Should().BeFalse();
        m.Closest!.Id.Should().Be("A");
        m.ClosestScore.Should().Be(1.0);
    }

    [Fact]
    public void NearIdenticalFamily_GivesNoFalseConflict()
    {
        // Real RLQ: distinct questions differ only in "number 1/2/3" (similarity 0.995).
        string Reason(int n) => $"Please identify the number {n} main reason contributing to the downtime (see glossary).";
        var previous = new[] { Q("R-1", Reason(1)), Q("R-2", Reason(2)), Q("R-3", Reason(3)) };
        var reworded2 = Reason(2).Replace("downtime", "unplanned downtime");

        var unchanged = IdentityCheckEngine.Compare([Q("R-1", Reason(1)), Q("R-2", Reason(2)), Q("R-3", Reason(3))], previous);
        var oneReworded = IdentityCheckEngine.Compare([Q("R-1", Reason(1)), Q("R-2", reworded2), Q("R-3", Reason(3))], previous);

        unchanged.Matches.Should().OnlyContain(m => m.Status == IdentityStatus.Unchanged);
        Single(oneReworded, "R-2").Status.Should().Be(IdentityStatus.WordingChanged);
        oneReworded.Matches.Count(m => m.Flagged).Should().Be(1);
    }

    [Fact]
    public void SharedQuestionText_SwappedIds_AreFoundThroughTheMatchText()
    {
        // GD: two ids share one question text; only the answers' requested types tell them apart.
        const string d = "Number of IT personnel within the 1st line of defence (LoD)";
        IdentityItem Gd(string id, string types) => Q(id, d, matchText: d + "\n" + types);
        const string ftes = "# of IT 1st LoD FTEs: integer (whole number) greater than or equal to 0.";
        const string turnover = "% of IT 1st LoD staff turnover: decimal number between 0 and 100 (inclusive).";

        var unchanged = IdentityCheckEngine.Compare([Gd("G-1", ftes), Gd("G-2", turnover)], [Gd("G-1", ftes), Gd("G-2", turnover)]);
        var swapped = IdentityCheckEngine.Compare([Gd("G-1", turnover), Gd("G-2", ftes)], [Gd("G-1", ftes), Gd("G-2", turnover)]);

        unchanged.Matches.Should().OnlyContain(m => m.Status == IdentityStatus.Unchanged);
        swapped.Matches.Should().OnlyContain(m => m.Status == IdentityStatus.Conflict && m.Swapped);
    }

    [Fact]
    public void SameWording_ButDifferentMatchText_WithoutABetterCandidate_IsUnchanged()
    {
        // The answers' types changed; the question-level wording did not. That is reported at answer level.
        var r = IdentityCheckEngine.Compare([Q("G-1", "Same question", matchText: "Same question\nnew type")],
                                            [Q("G-1", "Same question", matchText: "Same question\nold type")]);

        Single(r, "G-1").Status.Should().Be(IdentityStatus.Unchanged);
        Single(r, "G-1").Flagged.Should().BeFalse();
    }

    [Theory]
    [InlineData(0.80, IdentityStatus.NewIdLookalike)]
    [InlineData(0.81, IdentityStatus.NewId)]
    public void Threshold_IsInclusive(double threshold, IdentityStatus expected)
    {
        // 2 edits in 10 characters → similarity exactly 0.80.
        var r = IdentityCheckEngine.Compare([Q("N", "abcdefghXY")], [Q("P", "abcdefghij")], threshold);

        Single(r, "N").Status.Should().Be(expected);
    }

    [Fact]
    public void TiedCandidates_AreAllListed_SameNumberFirst()
    {
        var r = IdentityCheckEngine.Compare(
            [Q("N", Backup, number: "7")],
            [Q("P1", Backup, number: "3"), Q("P2", Backup, number: "7"), Q("P3", Access, number: "7")]);

        var m = Single(r, "N");
        m.Status.Should().Be(IdentityStatus.NewIdLookalike);
        m.Candidates.Select(c => c.Id).Should().Equal("P2", "P1");
        r.Retired.Where(x => x.ClaimedBy.Count > 0).Select(x => x.Previous.Id).Should().BeEquivalentTo("P1", "P2");
    }

    [Fact]
    public void UnusableIds_AreListed_AndExcluded()
    {
        var r = IdentityCheckEngine.Compare(
            [Q(null, Backup), Q("D", Access), Q("D", Vendor), Q("W", "  "), Q("X", Patch), Q("A", Backup)],
            [Q("X", Patch), Q("X", Vendor), Q("A", Backup)]);

        r.Unusable.Select(u => (u.Side, u.Id, u.Reason)).Should().BeEquivalentTo(new[]
        {
            (IdentitySide.Current, (string?)null, UnusableReason.Blank),
            (IdentitySide.Current, "D", UnusableReason.Duplicate),
            (IdentitySide.Current, "D", UnusableReason.Duplicate),
            (IdentitySide.Current, "W", UnusableReason.NoWording),
            (IdentitySide.Previous, "X", UnusableReason.Duplicate),
            (IdentitySide.Previous, "X", UnusableReason.Duplicate),
        });
        r.Matches.Select(m => (m.Current.Id, m.Status)).Should().BeEquivalentTo(new[]
        {
            ("X", IdentityStatus.NotComparable),
            ("A", IdentityStatus.Unchanged),
        });
        r.Retired.Should().BeEmpty();
    }

    [Fact]
    public void KnownUnusable_PreviousId_MakesTheCurrentItemNotComparable()
    {
        var r = IdentityCheckEngine.Compare([Q("G-1", Backup)], [],
            knownUnusable: [new UnusableId(IdentitySide.Previous, 4, "G-1", UnusableReason.Unparseable)]);

        r.Matches.Single().Status.Should().Be(IdentityStatus.NotComparable);
        r.Unusable.Should().ContainSingle().Which.Reason.Should().Be(UnusableReason.Unparseable);
    }

    [Fact]
    public void NewIdWithoutLookalike_AndRetiredIdWithoutClaim_AreListedUnflagged()
    {
        var r = IdentityCheckEngine.Compare([Q("A", Backup), Q("N", Patch)], [Q("A", Backup), Q("R", Vendor)]);

        Single(r, "N").Should().BeEquivalentTo(new { Status = IdentityStatus.NewId, Flagged = false });
        r.Retired.Single().Should().BeEquivalentTo(new { ClaimedBy = Array.Empty<string>() });
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    [InlineData(double.NaN)]
    public void InvalidThreshold_Throws(double threshold) =>
        FluentActions.Invoking(() => IdentityCheckEngine.Compare([], [], threshold))
            .Should().Throw<ArgumentOutOfRangeException>();
}
