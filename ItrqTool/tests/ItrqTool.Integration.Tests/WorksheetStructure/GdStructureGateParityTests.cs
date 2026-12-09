using System.IO;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Infrastructure;
using ItrqTool.Integration.Tests.GdV01;
using ItrqTool.Tasks.GeneralData;
using ItrqTool.Tasks.WorksheetStructure;

namespace ItrqTool.Integration.Tests.WorksheetStructure;

/// <summary>
/// GD validation now checks the row-2 headers stated in its structure file (configs/gd-vNN.json)
/// instead of loading schemas/gd-vNN.structure.json. This proves the two gates are indistinguishable
/// on real workbooks: for every combination below, the legacy schema-file mediator and the in-memory
/// mediator built from the production structure file return the same outcome and byte-identical
/// findings (check result text and cell addresses).
/// </summary>
public sealed class GdStructureGateParityTests
{
    private const string SheetName = "General Data";

    [Theory]
    [InlineData("v01", "v01", true)]    // correct v01 workbook → Match
    [InlineData("v01", "v01", false)]   // blank header row     → Mismatch
    [InlineData("v02", "v01", true)]    // v02 workbook given as v01
    [InlineData("v01", "v02", true)]    // v01 workbook given as v02
    [InlineData("v02", "v02", true)]    // correct v02 workbook → Match
    [InlineData("v02", "v02", false)]   // blank header row     → Mismatch
    public void StructureFileGate_EqualsLegacySchemaFileGate(string workbookVersion, string checkedAs, bool stampHeader)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ItrqTool-gd-gate-parity-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "workbook.xlsx");
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add(SheetName);
                if (stampHeader) StructureHeaderStamper.Stamp(ws, "gd", workbookVersion);
                wb.SaveAs(path);
            }

            var reader = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
            var structure = GdStructureLoader.Load(File.ReadAllText(GdStructureTestJson.ProductionPath(checkedAs)), checkedAs);
            var inMemory = new InMemoryWorksheetStructureMediator(
                reader, [new SchemaVerificationStrategyV1()],
                new Dictionary<WorksheetSchemaRef, WorksheetStructureSchema>
                {
                    [structure.SchemaRef] = structure.ToWorksheetSchema(),
                });

            var legacy = StructureGateTestSupport.Mediator(reader).Verify(path, new WorksheetSchemaRef("gd", checkedAs));
            var fromStructureFile = inMemory.Verify(path, structure.SchemaRef);

            fromStructureFile.Outcome.Should().Be(legacy.Outcome);
            fromStructureFile.AssetErrorReason.Should().Be(legacy.AssetErrorReason);
            fromStructureFile.Findings.Should().BeEquivalentTo(legacy.Findings, o => o.WithStrictOrdering());

            var expectMatch = workbookVersion == checkedAs && stampHeader;
            legacy.Outcome.Should().Be(expectMatch ? WorksheetStructureOutcome.Match : WorksheetStructureOutcome.Mismatch,
                "the case must exercise the intended branch");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
