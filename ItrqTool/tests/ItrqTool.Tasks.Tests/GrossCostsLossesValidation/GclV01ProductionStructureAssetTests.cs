using FluentAssertions;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using Xunit;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

// configs/gcl-v01.json describes the 2025 template's "Gross costs and losses" sheet: title B2, fields
// on rows 3–6 (labels B, values C), totals row 7 (label D7, totals E7/F7), table header row 9 and the
// 1,081 numbered rows 10–1090.
public sealed class GclV01ProductionStructureAssetTests
{
    private static string ProductionPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return Path.Combine(
            dir?.FullName ?? throw new InvalidOperationException("Solution root (.slnx) not found above test output directory."),
            "configs", "gcl-v01.json");
    }

    private static GclStructure Load() => GclStructureLoader.Load(File.ReadAllText(ProductionPath()), "v01");

    [Fact]
    public void ProductionFile_Loads_WithTheTemplateSheetFieldsAndTotals()
    {
        var s = Load();

        s.SheetName.Should().Be("Gross costs and losses");
        (s.Title!.Column, s.Title.Row).Should().Be(("B", 2));
        s.Title.Text.Should().StartWith("Gross costs and losses and financial recoveries in line with Regulation (EU) 2022/2554 (DORA)");
        (s.Fields!.LabelColumn, s.Fields.ValueColumn).Should().Be(("B", "C"));
        s.Fields.Roles().Select(r => (r.Role, r.Spec!.Row, r.Spec.Label)).Should().Equal(
            ("referenceYear", 3, "Reference year (e.g. 2025)"),
            ("yearType", 4, "Accounting vs Calendar year"),
            ("referencePeriod", 5, "Reference period (e.g Jan-Dec meaning 01/01-31/12)"),
            ("comments", 6, "Comments"));
        (s.Totals!.Row, s.Totals.LabelColumn, s.Totals.Label).Should().Be((7, "D", "Total for the reference year"));
    }

    [Fact]
    public void ProductionFile_DescribesTheIncidentTableOfThe2025Template()
    {
        var t = Load().Table!;

        (t.HeaderRow, t.FirstRow, t.LastRow).Should().Be((9, 10, 1090));
        t.Columns!.Roles().Select(r => (r.Role, r.Spec!.Column, r.Spec.Header)).Should().Equal(
            ("number", "B", "Number of incident"),
            ("submissionDate", "C", "Date of the submission of the final incident report"),
            ("incidentReference", "D", "Incident reference number"),
            ("grossCosts", "E", "Gross costs and losses of the incident in the reference year (1000s of units)"),
            ("recoveries", "F", "Recoveries of the incident in the reference year (1000s of units)"));
    }
}
