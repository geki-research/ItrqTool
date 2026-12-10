using FluentAssertions;
using ItrqTool.Tasks.RiskLevelExposureValidation;
using Xunit;

namespace ItrqTool.Tasks.Tests.RiskLevelExposureValidation;

// configs/rle-v01.json describes the 2025 template's "IT Risk Level Assessment" sheet: headers copied
// verbatim from row 2, four domains on rows 3/5/7/9 with their answers on rows 4/6/8/10.
public sealed class RleV01ProductionStructureAssetTests
{
    private static string ProductionPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return Path.Combine(
            dir?.FullName ?? throw new InvalidOperationException("Solution root (.slnx) not found above test output directory."),
            "configs", "rle-v01.json");
    }

    private static RleStructure Load() => RleStructureLoader.Load(File.ReadAllText(ProductionPath()), "v01");

    [Fact]
    public void ProductionFile_Loads_WithTheTemplateSheetAndColumns()
    {
        var s = Load();

        s.SheetName.Should().Be("IT Risk Level Assessment");
        s.HeaderRow.Should().Be(2);
        s.Columns!.Roles().Select(r => (r.Role, r.Spec!.Column))
            .Should().Equal(("domain", "D"), ("previousAnswer", "E"), ("previousExplanation", "F"),
                            ("answer", "G"), ("explanation", "H"), ("providedBy", "K"));
        s.Columns.Answer!.Header.Should().Be("↓ Overall IT Risk Level Self-Assessment ↓");
        s.Columns.Domain!.Header.Should().Contain("(1 January 2025 to 31  December 2025)");
    }

    [Fact]
    public void ProductionFile_ListsTheFourDomainsOfThe2025Template()
    {
        Load().DomainList.Select(d => (d.Row, d.Name, d.AnswerRow)).Should().Equal(
            (3, "IT security risk", 4),
            (5, "IT availability and continuity risk", 6),
            (7, "IT change risk", 8),
            (9, "IT data integrity risk", 10));
    }
}
