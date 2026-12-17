using FluentAssertions;
using Xunit;
using ItrqTool.Domain;

namespace ItrqTool.Domain.Tests;

public sealed class OutputNamePlaceholdersTests
{
    private static readonly DateTimeOffset RunTime = new(2026, 12, 17, 14, 30, 5, TimeSpan.FromHours(1));

    // ── parsing ──────────────────────────────────────────────────────────────

    [Fact]
    public void TryParse_RecognisesAllKinds_CaseInsensitively()
    {
        OutputNamePlaceholders.TryParse(
                "[[RUNTIMESTAMP]]_[[load.output:FileNameExclExt]]_[[x.y.z:fileNameInclExt]]_[[filenameinclext]]",
                out var placeholders, out var error)
            .Should().BeTrue(error);

        placeholders.Select(p => p.Kind).Should().Equal(
            OutputNamePlaceholderKind.RunTimestamp,
            OutputNamePlaceholderKind.UpstreamFileName,
            OutputNamePlaceholderKind.UpstreamFileName,
            OutputNamePlaceholderKind.TaskFileName);
        placeholders[1].Reference.Should().Be(new TaskOutputRef("load", "output"));
        placeholders[1].IncludeExtension.Should().BeFalse();
        placeholders[2].Reference.Should().Be(new TaskOutputRef("x", "y.z"),
            because: "like input references, the reference splits on the first '.'");
        placeholders[2].IncludeExtension.Should().BeTrue();
        placeholders[3].IncludeExtension.Should().BeTrue();
    }

    [Fact]
    public void TryParse_NameWithoutPlaceholders_IsValidAndEmpty()
    {
        OutputNamePlaceholders.TryParse("checklist.xlsx", out var placeholders, out _).Should().BeTrue();
        placeholders.Should().BeEmpty();
    }

    [Theory]
    [InlineData("[[timestamp]].xlsx", "unknown placeholder [[timestamp]]")]
    [InlineData("[[sourceFileName]]", "unknown placeholder [[sourceFileName]]")]
    [InlineData("[[load.output:stem]]", "unknown file-name part 'stem'")]
    [InlineData("[[load:fileNameInclExt]]", "malformed reference 'load'")]
    [InlineData("[[.output:fileNameInclExt]]", "malformed reference '.output'")]
    [InlineData("[[load.:fileNameInclExt]]", "malformed reference 'load.'")]
    [InlineData("[[runTimestamp].xlsx", "malformed placeholder")]
    [InlineData("x]]_[[runTimestamp]]", "malformed placeholder")]
    public void TryParse_Rejects(string outputName, string expected)
    {
        OutputNamePlaceholders.TryParse(outputName, out _, out var error).Should().BeFalse();
        error.Should().Contain(expected);
    }

    // ── resolving (session) ──────────────────────────────────────────────────

    [Fact]
    public void Resolve_FillsSessionKinds_AndLeavesTaskKind()
    {
        var resolved = OutputNamePlaceholders.Resolve(
            "[[load.output:fileNameExclExt]]_[[runTimestamp]]_[[load.output:fileNameInclExt]]_[[fileNameExclExt]].xlsx",
            r => r == new TaskOutputRef("load", "output") ? @"C:\work\CLQ response OU-17.xlsx" : null,
            RunTime);

        resolved.Should().Be("CLQ response OU-17_20261217-143005_CLQ response OU-17.xlsx_[[fileNameExclExt]].xlsx");
    }

    [Fact]
    public void Resolve_UnrecordedReference_Throws()
    {
        var act = () => OutputNamePlaceholders.Resolve("[[load.output:fileNameInclExt]]", _ => null, RunTime);
        act.Should().Throw<InvalidOperationException>().WithMessage("*'load'*has not run yet*");
    }

    [Fact]
    public void Resolve_InvalidName_Throws()
    {
        var act = () => OutputNamePlaceholders.Resolve("[[nope]]", _ => null, RunTime);
        act.Should().Throw<ArgumentException>();
    }

    // ── task file name ───────────────────────────────────────────────────────

    [Fact]
    public void FillTaskFileName_FillsBothParts_AndLeavesOthers()
    {
        var filled = OutputNamePlaceholders.FillTaskFileName(
            "[[fileNameExclExt]]_[[FILENAMEINCLEXT]]_[[other]]", "resp_2026.xlsx", out var any);

        any.Should().BeTrue();
        filled.Should().Be("resp_2026_resp_2026.xlsx_[[other]]");
    }

    [Fact]
    public void FillTaskFileName_NoPlaceholder_ReportsNothingFilled()
    {
        OutputNamePlaceholders.FillTaskFileName("fixed.xlsx", "resp.xlsx", out var any).Should().Be("fixed.xlsx");
        any.Should().BeFalse();
    }

    [Fact]
    public void TaskFileNamePlaceholders_ListsOnlyTaskKind()
    {
        OutputNamePlaceholders.TaskFileNamePlaceholders("[[runTimestamp]]_[[fileNameInclExt]]_[[fileNameInclExt]]")
            .Should().Equal("[[fileNameInclExt]]");
        OutputNamePlaceholders.TaskFileNamePlaceholders("plain.xlsx").Should().BeEmpty();
    }
}
