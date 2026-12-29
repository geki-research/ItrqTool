using FluentAssertions;
using Xunit;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>
/// Last year's cessation cell ends an agreement only when it holds a date (user decision 2026-12-28). 'Europol EC3'
/// (last year's row 6) is not listed this year; in the clean workbooks it has a cessation date.
/// </summary>
public sealed class IsaCessationTextTests
{
    [Theory]
    [InlineData("n/a")]
    [InlineData("-")]
    [InlineData("ongoing")]
    [InlineData("2025")]
    [InlineData("31.02.2025")]
    [InlineData("12:30")]
    public async Task TextThatIsNoDate_TheMissingAgreementIsReported(string text)
    {
        var report = await Isa(previous: ws => ws.Cell("D6").Value = text);

        report.Findings.Should().ContainSingle(Dump(report.Findings))
            .Which.CheckResult.Should().StartWith("Agreement 'Europol EC3' is listed in last year's response (B6)");
    }

    [Theory]
    [InlineData("31.12.2024")]
    [InlineData("1.2.2025")]
    [InlineData("2024-12-31")]
    [InlineData("31/12/2024")]
    [InlineData("12/31/2024")]
    [InlineData("31 December 2024")]
    [InlineData("31. Dezember 2024")]
    [InlineData("5. Jänner 2025")]
    [InlineData(" 31.12.2024 ")]
    [InlineData("31.12.2024 00:00")]
    [InlineData("2024-12-31 00:00:00")]
    [InlineData("December 31 2024")]
    public async Task ADateEnteredAsText_EndsTheAgreement(string text)
    {
        var report = await Isa(previous: ws => ws.Cell("D6").Value = text);

        report.Findings.Should().BeEmpty(Dump(report.Findings));
    }
}
