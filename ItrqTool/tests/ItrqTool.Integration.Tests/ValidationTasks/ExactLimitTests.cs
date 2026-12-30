using ClosedXML.Excel;
using FluentAssertions;
using Xunit;
using static ItrqTool.Integration.Tests.ValidationTasks.ValidationTrio;

namespace ItrqTool.Integration.Tests.ValidationTasks;

/// <summary>Values that lie exactly at a limit: no rounding error and no time of day may decide.</summary>
public sealed class ExactLimitTests
{
    // 120.51 - 120.505 is a little more than 0.005 for a double.
    [Theory]
    [InlineData(120.505, 120.51, false)]
    [InlineData(10.005, 10.01, false)]
    [InlineData(120.505, 120.5, false)]
    [InlineData(120.505, 120.5101, true)]
    [InlineData(987654321.505, 987654321.51, false)]
    [InlineData(987654321.505, 987654321.511, true)]
    public async Task GclTotal_OffByTheTolerance_IsNoFinding(double amount, double total, bool reported)
    {
        void Edit(IXLWorksheet ws, string amountColumn, string otherRows)
        {
            ws.Range(otherRows).Clear(XLClearOptions.Contents);
            ws.Cell($"{amountColumn}10").Value = amount;
            ws.Cell("E7").Value = total;
            ws.Cell("F7").Value = 20;
        }

        var v01 = await Gcl01(ws => Edit(ws, "E", "C11:F12"));
        var v02 = await Gcl02(ws => Edit(ws, "F", "C11:I12"));

        v01.Findings.Select(f => f.CellAddresses).Should().Equal(reported ? ["E7"] : [], Dump(v01.Findings));
        v02.Findings.Select(f => f.CellAddresses).Should().Equal(reported ? ["E7"] : [], Dump(v02.Findings));
    }

    [Fact]
    public async Task IsaCessation_OnTheDayOfValidation_IsNotEarlier()
    {
        var report = await Isa(current: ws =>
        {
            ws.Cell("C5").Value = new DateTime(2025, 9, 30, 14, 30, 0);
            ws.Cell("D5").Value = new DateTime(2025, 9, 30);
        });

        report.Findings.Should().BeEmpty(Dump(report.Findings));
    }

    [Fact]
    public async Task IsaCessation_OnTheDayBefore_IsEarlier_AlsoWithATime()
    {
        var report = await Isa(current: ws =>
        {
            ws.Cell("C5").Value = new DateTime(2025, 9, 30);
            ws.Cell("D5").Value = new DateTime(2025, 9, 29, 23, 0, 0);
        });

        report.Findings.Should().ContainSingle(Dump(report.Findings)).Which.CellAddresses.Should().Be("D5");
    }
}
