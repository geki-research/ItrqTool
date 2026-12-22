using FluentAssertions;
using ItrqTool.Tasks.GrossCostsLossesValidation;
using Xunit;

namespace ItrqTool.Tasks.Tests.GrossCostsLossesValidation;

// configs/gcl-v02.json describes the 2025H2-2026H1 template's "Gross costs and losses" sheet: title B2,
// fields on rows 3–6 (labels B, values C; C5's label now reads "e.g."), totals label D7 with the totals at
// E7/F7 (as the template ships them, although the amount columns moved to F/G), table header row 9 with
// eight columns B–I and the 1,081 numbered rows 10–1090.
public sealed class GclV02ProductionStructureAssetTests
{
    private static string ProductionPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return Path.Combine(
            dir?.FullName ?? throw new InvalidOperationException("Solution root (.slnx) not found above test output directory."),
            "configs", "gcl-v02.json");
    }

    private static GclStructure Load() => GclStructureLoader.Load(File.ReadAllText(ProductionPath()), "v02");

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
            ("referencePeriod", 5, "Reference period (e.g. Jan-Dec meaning 01/01-31/12)"),
            ("comments", 6, "Comments"));
        (s.Totals!.Row, s.Totals.LabelColumn, s.Totals.Label).Should().Be((7, "D", "Total for the reference year"));
        s.TotalsGrossCell().Should().Be(("E", 7));
        s.TotalsRecoveriesCell().Should().Be(("F", 7));
    }

    [Fact]
    public void ProductionFile_DescribesTheIncidentTableOfThe2025H2Template()
    {
        var s = Load();

        (s.Table!.HeaderRow, s.Table.FirstRow, s.Table.LastRow).Should().Be((9, 10, 1090));
        s.TableRoles().Select(r => (r.Role, r.Spec!.Column, r.Spec.Header)).Should().Equal(
            ("number", "B", "Number of incident"),
            ("submissionDate", "C", "Date of the submission of the final incident report"),
            ("feIncidentReference", "D", "Incident reference code provided by the financial entity in line with field 2.1. as specified in the EBA Joint Technical Standards on major incident reporting"),
            ("caIncidentReference", "E", "Incident reference code provided by the competent authority in line with field 3.1. as specified in the EBA Joint Technical Standards on major incident reporting"),
            ("grossCosts", "F", "Gross costs and losses of the incident in the reference year (1000s of units)"),
            ("recoveries", "G", "Recoveries of the incident in the reference year (1000s of units)"),
            ("submittingEntityCode", "H", "Identification code of the entity submitting the report in line with field 1.3. as specified in the EBA Joint Technical Standards on major incident reporting"),
            ("affectedEntityLei", "I", "LEI code of the financial entity affected in line with field 1.6. as specified in the EBA Joint Technical Standards on major incident reporting"));
    }
}
