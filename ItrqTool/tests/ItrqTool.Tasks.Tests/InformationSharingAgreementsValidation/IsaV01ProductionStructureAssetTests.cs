using FluentAssertions;
using ItrqTool.Tasks.InformationSharingAgreementsValidation;
using Xunit;

namespace ItrqTool.Tasks.Tests.InformationSharingAgreementsValidation;

// configs/isa-v01.json describes the 2025 template's "Information sharing agreements" sheet: title B2,
// header row 3 (B–E) and the agreement table on rows 4–535 (where the table formatting ends; user
// decision 2026-12-18 — the template's Date DV on C/D runs on to row 1000).
public sealed class IsaV01ProductionStructureAssetTests
{
    private static string ProductionPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !dir.EnumerateFiles("*.slnx").Any())
            dir = dir.Parent;
        return Path.Combine(
            dir?.FullName ?? throw new InvalidOperationException("Solution root (.slnx) not found above test output directory."),
            "configs", "isa-v01.json");
    }

    private static IsaStructure Load() => IsaStructureLoader.Load(File.ReadAllText(ProductionPath()), "v01");

    [Fact]
    public void ProductionFile_Loads_WithTheTemplateSheetAndTitle()
    {
        var s = Load();

        s.SheetName.Should().Be("Information sharing agreements");
        (s.Title!.Column, s.Title.Row, s.Title.Text).Should().Be(
            ("B", 2, "Information-sharing arrangements in line with Article 45 of Regulation (EU) 2022/2554"));
    }

    [Fact]
    public void ProductionFile_DescribesTheAgreementTableOfThe2025Template()
    {
        var t = Load().Table!;

        (t.HeaderRow, t.FirstRow, t.LastRow).Should().Be((3, 4, 535));
        t.Columns!.Roles().Select(r => (r.Role, r.Spec!.Column, r.Spec.Header)).Should().Equal(
            ("name", "B", "Name"),
            ("validationDate", "C", "Date of validation of membership"),
            ("cessationDate", "D", "Date of cessation of membership"),
            ("scope", "E", "Scope of information exchange"));
    }
}
