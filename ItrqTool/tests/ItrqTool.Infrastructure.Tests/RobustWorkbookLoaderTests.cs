using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Infrastructure;

namespace ItrqTool.Infrastructure.Tests;

// Regression coverage for BL-051: a LibreOffice-authored workbook carrying a legacy VML
// cell-comment shape fails inside ClosedXML's XLWorkbook constructor before any worksheet
// lookup ("Sequence contains no matching element"). The fixture below reproduces that exact
// crash; RobustWorkbookLoader strips the comment/VML parts on the load-failure path and retries.
public sealed class RobustWorkbookLoaderTests
{
    private static string CrashingFixturePath() =>
        Path.Combine(AppContext.BaseDirectory, "assets", "lo-repro-CRASHING_comment.xlsx");

    private static ClosedXmlExcelStructureReader Reader() =>
        new(NullLogger<ClosedXmlExcelStructureReader>.Instance);

    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-infra-robustloader-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void PlainXLWorkbookCtor_OnLibreOfficeCommentFixture_Throws()
    {
        var act = () => new XLWorkbook(CrashingFixturePath());

        act.Should().Throw<Exception>("the LibreOffice legacy-VML comment shape is not parseable by ClosedXML");
    }

    [Fact]
    public void GetWorksheetNames_OnLibreOfficeCommentFixture_LoadsViaSanitizerAndListsAllSheets()
    {
        var names = Reader().GetWorksheetNames(CrashingFixturePath());

        names.Should().BeEquivalentTo(new[] { "Sheet1_blank", "Sheet2_cellcomment", "Sheet3_namedrange" });
    }

    [Fact]
    public void ReadCells_OnLibreOfficeCommentFixture_SeededNumericCellSurvivesSanitization()
    {
        var result = Reader().ReadCells(CrashingFixturePath(), "Sheet2_cellcomment", new[] { "B2:B2" });

        result.Should().ContainKey("B2");
        result["B2"].NativeValue.Should().Be(42d);
    }

    [Fact]
    public void ReadCells_OnNormalWorkbook_FastPathUnchanged()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var filePath = Path.Combine(dir, "normal.xlsx");
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Sheet1");
                ws.Cell("B2").Value = 7;
                wb.SaveAs(filePath);
            }

            var result = Reader().ReadCells(filePath, "Sheet1", new[] { "B2:B2" });

            result.Should().ContainKey("B2");
            result["B2"].NativeValue.Should().Be(7d);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── failures name their real cause ────────────────────────────────────────

    private static void InDir(Action<string> test)
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try { test(dir); }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    private static string Book(string dir)
    {
        var path = Path.Combine(dir, "book.xlsx");
        using var wb = new XLWorkbook();
        wb.Worksheets.Add("S").Cell("A1").Value = "x";
        wb.SaveAs(path);
        return path;
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Write)]
    public void AWorkbookOpenInAnotherProgram_IsAnIoErrorThatSaysSo(FileShare share) => InDir(dir =>
    {
        var path = Book(dir);
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, share);

        var act = () => Reader().GetWorksheetNames(path);

        act.Should().Throw<IOException>().WithMessage($"Workbook '{path}' can't be read because another program, probably Excel, has it open.*");
    });

    // Another program that only reads the file, or allows others to read it, is no obstacle where it was none before.
    [Theory]
    [InlineData(FileAccess.Read, FileShare.Read)]
    [InlineData(FileAccess.Read, FileShare.ReadWrite)]
    public void AWorkbookThatIsOnlyRead_CanBeOpened(FileAccess access, FileShare share) => InDir(dir =>
    {
        var path = Book(dir);
        using var held = new FileStream(path, FileMode.Open, access, share);

        Reader().GetWorksheetNames(path).Should().Equal("S");
    });

    [Fact]
    public void AFileThatIsNoWorkbook_NamesTheFirstFailure() => InDir(dir =>
    {
        var path = Path.Combine(dir, "no.xlsx");
        File.WriteAllText(path, "no workbook");
        string cause = "";
        try { using var _ = new XLWorkbook(path); } catch (Exception ex) { cause = ex.Message; }

        var act = () => Reader().GetWorksheetNames(path);

        act.Should().Throw<InvalidOperationException>().WithMessage($"Workbook '{path}' could not be loaded*{cause}*");
        cause.Should().NotBeEmpty();
    });
}
