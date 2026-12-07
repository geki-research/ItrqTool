using System.IO;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Infrastructure;
using ItrqTool.Tasks.WorksheetStructure;
using ItrqTool.Integration.Tests.WorksheetStructure;
using ItrqTool.Integration.Tests.GdV01;

namespace ItrqTool.Integration.Tests.GdV02PrevV01;

/// <summary>
/// Positively proves that <see cref="GdV02PrevV01BaselineFactory.WriteCurrent"/> stamps the (gd,v02)
/// structure header so that StructureGate returns Match. Exercises the stamp path before E2
/// depends on it (GD-E1 lesson 19).
/// </summary>
public sealed class GdV02PrevV01FixtureStampSmokeTests
{
    [Fact]
    public void WriteCurrent_DefaultStamp_StructureGateReturnsMatch()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gd-stamp-smoke-{Guid.NewGuid():N}.xlsx");
        try
        {
            GdV02PrevV01BaselineFactory.WriteCurrent(path);

            var reader   = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
            var mediator = StructureGateTestSupport.Mediator(reader);

            var result = mediator.Verify(path, new WorksheetSchemaRef("gd", "v02"));
            result.Outcome.Should().Be(WorksheetStructureOutcome.Match);
        }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }

    [Fact]
    public void WritePrevious_IsAV01Workbook_StructureGateReturnsMatchForV01Only()
    {
        var path = Path.Combine(Path.GetTempPath(), $"gd-stamp-smoke-{Guid.NewGuid():N}.xlsx");
        try
        {
            GdV02PrevV01BaselineFactory.WritePrevious(path);

            var reader   = new ClosedXmlExcelStructureReader(NullLogger<ClosedXmlExcelStructureReader>.Instance);
            var mediator = StructureGateTestSupport.Mediator(reader);

            mediator.Verify(path, new WorksheetSchemaRef("gd", "v01")).Outcome.Should().Be(WorksheetStructureOutcome.Match);
            mediator.Verify(path, new WorksheetSchemaRef("gd", "v02")).Outcome.Should().Be(WorksheetStructureOutcome.Mismatch);
        }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }
}
