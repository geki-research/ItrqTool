using ClosedXML.Excel; // test fixture creation only
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Domain.Reporting;
using ItrqTool.Tasks;

namespace ItrqTool.Tasks.Tests;

public sealed class ControlLevelQuestionDiffTaskTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-tdiff-tests", Guid.NewGuid().ToString("N"));

    private static ControlLevelQuestionDiffTask MakeTask(
        IExcelStructureReader? reader = null,
        IHtmlReportWriter? htmlWriter = null)
    {
        var r = reader ?? Substitute.For<IExcelStructureReader>();
        var w = htmlWriter ?? Substitute.For<IHtmlReportWriter>();
        return new ControlLevelQuestionDiffTask(r, w, NullLogger<ControlLevelQuestionDiffTask>.Instance);
    }

    private static IReadOnlyList<ExcelRowStructure> MinimalRows() =>
    [
        new ExcelRowStructure(1, new Dictionary<string, ExcelCellStructure>
        {
            ["C"] = new("1.1) What is risk?", null, null, null)
        })
    ];

    // â”€â”€ Success path â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    [Fact]
    public async Task ExecuteAsync_ValidInputs_SucceedsAndOutputFileExists()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Create minimal synthetic workbooks so file-existence check passes
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Control Level Questions");
                ws.Cell(1, 3).Value = "1.1) What is risk?";
                wb.SaveAs(previousPath);
            }
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("Control Level Questions");
                ws.Cell(1, 3).Value = "1.1) What is risk?";
                wb.SaveAs(currentPath);
            }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            const string configJson = """{"sheetName":"Control Level Questions","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""";
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            var reportPath = Path.Combine(dir, "report.html");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns(MinimalRows());

            var htmlWriter = Substitute.For<IHtmlReportWriter>();
            htmlWriter.When(w => w.WriteReport(Arg.Any<HtmlDiffReportData>(), Arg.Any<string>()))
                .Do(ci => File.WriteAllText(ci.ArgAt<string>(1), "<html/>"));

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            File.Exists(reportPath).Should().BeTrue();
            result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Info);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_Success_OutputPathEndsWithHtml()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            const string configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""";
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            var reportPath = Path.Combine(dir, "report.html");

            string? capturedPath = null;
            var htmlWriter = Substitute.For<IHtmlReportWriter>();
            htmlWriter.When(w => w.WriteReport(Arg.Any<HtmlDiffReportData>(), Arg.Any<string>()))
                .Do(ci => capturedPath = ci.ArgAt<string>(1));

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            capturedPath.Should().NotBeNull();
            capturedPath!.Should().EndWith(".html");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // â”€â”€ Failure: missing parameter (one per key) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    [Theory]
    [InlineData("previousWorkbookFullFilename")]
    [InlineData("currentWorkbookFullFilename")]
    [InlineData("previousConfigurationFullFilename")]
    [InlineData("currentConfigurationFullFilename")]
    public async Task ExecuteAsync_MissingRequiredParameter_ReturnsFailureNamingMissingKey(string missingKey)
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var allParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["previousWorkbookFullFilename"] = "prev.xlsx",
                ["currentWorkbookFullFilename"] = "curr.xlsx",
                ["previousConfigurationFullFilename"] = "prev-config.json",
                ["currentConfigurationFullFilename"] = "curr-config.json"
            };
            allParams.Remove(missingKey);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "r.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = allParams
            };

            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains(missingKey));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // â”€â”€ Failure: file not found â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    [Fact]
    public async Task ExecuteAsync_ConfigFileNotFound_ReturnsFailureWithErrorMessage()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "r.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = Path.Combine(dir, "prev.xlsx"),
                    ["currentWorkbookFullFilename"] = Path.Combine(dir, "curr.xlsx"),
                    ["previousConfigurationFullFilename"] = Path.Combine(dir, "does-not-exist.json"),
                    ["currentConfigurationFullFilename"] = Path.Combine(dir, "also-missing.json")
                }
            };

            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // â”€â”€ ParseQuestions â€” explicit section ranges â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    [Fact]
    public async Task ExecuteAsync_QuestionsInSectionRange_AreParsedAndAppearInDiff()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            // row1=chapter, row2=section, row3=question, row4=outside range
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("CLQ");
                ws.Cell(1, 3).Value = "Chapter One";
                ws.Cell(2, 3).Value = "Section A";
                ws.Cell(3, 3).Value = "1.1) What is risk?";
                ws.Cell(4, 3).Value = "Outside range â€” should be skipped";
                wb.SaveAs(previousPath);
            }
            using (var wb = new XLWorkbook())
            {
                var ws = wb.Worksheets.Add("CLQ");
                ws.Cell(1, 3).Value = "Chapter One";
                ws.Cell(2, 3).Value = "Section A";
                ws.Cell(3, 3).Value = "1.1) What is a risk?"; // slightly different
                ws.Cell(4, 3).Value = "Outside range â€” should be skipped";
                wb.SaveAs(currentPath);
            }

            var configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[1],"sectionRows":["2:3-3"]}""";
            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            var reportPath = Path.Combine(dir, "report.html");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), "CLQ").Returns(
            [
                new ExcelRowStructure(1, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("Chapter One", null, null, null) }),
                new ExcelRowStructure(2, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("Section A", null, null, null) }),
                new ExcelRowStructure(3, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("1.1) What is risk?", null, null, null) }),
                new ExcelRowStructure(4, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("Outside range", null, null, null) })
            ]);

            var htmlWriter = Substitute.For<IHtmlReportWriter>();

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            // 1 question parsed from previous â†’ "Compared 1 questions"
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Info && m.Text.Contains("Compared 1 question"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_RowsOutsideSectionRange_AreSkipped()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            // Section range is rows 10-20 but we only supply rows 1-2 â†’ nothing in range
            var configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["9:10-20"]}""";
            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            var reportPath = Path.Combine(dir, "report.html");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), "CLQ").Returns(
            [
                new ExcelRowStructure(1, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("Outside", null, null, null) }),
                new ExcelRowStructure(2, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("Also outside", null, null, null) }),
            ]);

            var htmlWriter = Substitute.For<IHtmlReportWriter>();

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Info &&
                m.Text.Contains("0 added, 0 removed, 0 changed"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_InvalidSectionRowsFormat_ReturnsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            await File.WriteAllTextAsync(previousConfigPath,
                """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["badformat"]}""");
            await File.WriteAllTextAsync(currentConfigPath,
                """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""");

            var reportPath = Path.Combine(dir, "report.html");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), "CLQ").Returns([]);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // â”€â”€ Two different configs applied independently â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    [Fact]
    public async Task ExecuteAsync_SeparateConfigs_EachAppliedToItsOwnWorkbook()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("PreviousSheet"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CurrentSheet"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            // Each config declares its own sheetName
            await File.WriteAllTextAsync(previousConfigPath,
                """{"sheetName":"PreviousSheet","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""");
            await File.WriteAllTextAsync(currentConfigPath,
                """{"sheetName":"CurrentSheet","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""");

            var reportPath = Path.Combine(dir, "report.html");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var htmlWriter = Substitute.For<IHtmlReportWriter>();

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = reportPath },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            // previousConfig (sheetName "PreviousSheet") used for previousPath
            structureReader.Received(1).ReadRows(previousPath, "PreviousSheet");
            // currentConfig (sheetName "CurrentSheet") used for currentPath
            structureReader.Received(1).ReadRows(currentPath, "CurrentSheet");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // â”€â”€ reportTitle parameter â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    [Fact]
    public async Task ExecuteAsync_ReportTitleAbsent_DefaultsTitleIsUsed()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            const string configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""";
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            HtmlDiffReportData? captured = null;
            var htmlWriter = Substitute.For<IHtmlReportWriter>();
            htmlWriter.When(w => w.WriteReport(Arg.Any<HtmlDiffReportData>(), Arg.Any<string>()))
                .Do(ci => captured = ci.ArgAt<HtmlDiffReportData>(0));

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                    // reportTitle intentionally absent
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            captured.Should().NotBeNull();
            captured!.Title.Should().Be("Control Level Questions Diff Report");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_ReportTitlePresent_CustomTitleIsUsed()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            const string configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""";
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            HtmlDiffReportData? captured = null;
            var htmlWriter = Substitute.For<IHtmlReportWriter>();
            htmlWriter.When(w => w.WriteReport(Arg.Any<HtmlDiffReportData>(), Arg.Any<string>()))
                .Do(ci => captured = ci.ArgAt<HtmlDiffReportData>(0));

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath,
                    ["reportTitle"] = "My Custom Diff Title"
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            captured.Should().NotBeNull();
            captured!.Title.Should().Be("My Custom Diff Title");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // â”€â”€ Cancellation â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    [Fact]
    public async Task ExecuteAsync_AlreadyCancelledToken_ThrowsOperationCanceledException()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            File.WriteAllText(previousPath, "");
            File.WriteAllText(currentPath, "");
            const string configJson = """{"sheetName":"Control Level Questions","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""";
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "r.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var act = async () => await MakeTask().ExecuteAsync(ctx, cts.Token);
            await act.Should().ThrowAsync<OperationCanceledException>();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── B.2c display wiring: full DV/CF display strings on the report record ──────

    [Fact]
    public async Task ExecuteAsync_ChangedQuestionWithDvAndCfChange_PopulatesFullDisplayStrings()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            const string configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["1:2-2"]}""";
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            // Identical question text; DV operator and CF operator+value both change.
            // ExcelCellStructure positional order:
            // (TextValue, DvType, DvFormula, CfOperator, DvOperator, DvFormula2, CfType, CfValue, CfValue2)
            var previousRows = new List<ExcelRowStructure>
            {
                new(1, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("Section A", null, null, null) }),
                new(2, new Dictionary<string, ExcelCellStructure>
                {
                    ["C"] = new("What is risk?", null, null, null),
                    ["D"] = new(null, "Decimal", "0", "GreaterThan", "GreaterThan", null, "CellIs", "5", null)
                })
            };
            var currentRows = new List<ExcelRowStructure>
            {
                new(1, new Dictionary<string, ExcelCellStructure>
                    { ["C"] = new("Section A", null, null, null) }),
                new(2, new Dictionary<string, ExcelCellStructure>
                {
                    ["C"] = new("What is risk?", null, null, null),
                    ["D"] = new(null, "Decimal", "0", "LessThan", "LessThan", null, "CellIs", "10", null)
                })
            };

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(previousPath, "CLQ").Returns(previousRows);
            structureReader.ReadRows(currentPath, "CLQ").Returns(currentRows);

            HtmlDiffReportData? captured = null;
            var htmlWriter = Substitute.For<IHtmlReportWriter>();
            htmlWriter.When(w => w.WriteReport(Arg.Any<HtmlDiffReportData>(), Arg.Any<string>()))
                .Do(ci => captured = ci.ArgAt<HtmlDiffReportData>(0));

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"]      = previousPath,
                    ["currentWorkbookFullFilename"]       = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"]  = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            captured.Should().NotBeNull();
            captured!.Changed.Should().HaveCount(1);

            var c = captured.Changed[0].CellChanges.Should().ContainSingle().Subject;
            c.DvChanged.Should().BeTrue();
            c.CfChanged.Should().BeTrue();
            c.OldDvDisplay.Should().Be("Decimal, greater than, 0");
            c.NewDvDisplay.Should().Be("Decimal, less than, 0");
            c.OldCfDisplay.Should().Be("greater than 5");
            c.NewCfDisplay.Should().Be("less than 10");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Config hardening (#10): null-config fail + zero-content Warning ───────────

    [Fact]
    public async Task ExecuteAsync_PreviousConfigLiteralNull_FailsWithError()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            await File.WriteAllTextAsync(previousConfigPath, "null");
            await File.WriteAllTextAsync(currentConfigPath,
                """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains("Previous configuration is null"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_CurrentConfigLiteralNull_FailsWithError()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            await File.WriteAllTextAsync(previousConfigPath,
                """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""");
            await File.WriteAllTextAsync(currentConfigPath, "null");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains("Current configuration is null"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_EmptyObjectConfig_SucceedsWithZeroContentWarning()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("Control Level Questions"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("Control Level Questions"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            await File.WriteAllTextAsync(previousConfigPath, "{}");
            await File.WriteAllTextAsync(currentConfigPath, "{}");

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var htmlWriter = Substitute.For<IHtmlReportWriter>();

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Warning && m.Text.Contains("Previous configuration describes no sections"));
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Warning && m.Text.Contains("Current configuration describes no sections"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_EmptySectionRows_SucceedsWithZeroContentWarning()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var previousPath = Path.Combine(dir, "previous.xlsx");
            var currentPath = Path.Combine(dir, "current.xlsx");
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
            using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

            var previousConfigPath = Path.Combine(dir, "previous-config.json");
            var currentConfigPath = Path.Combine(dir, "current-config.json");
            const string configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":[]}""";
            await File.WriteAllTextAsync(previousConfigPath, configJson);
            await File.WriteAllTextAsync(currentConfigPath, configJson);

            var structureReader = Substitute.For<IExcelStructureReader>();
            structureReader.ReadRows(Arg.Any<string>(), Arg.Any<string>()).Returns([]);

            var htmlWriter = Substitute.For<IHtmlReportWriter>();

            var ctx = new TaskExecutionContext(
                TaskId: "diff",
                InputPaths: new Dictionary<string, string>(),
                OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
                Logger: NullLogger.Instance,
                WorkingDirectory: dir)
            {
                Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["previousWorkbookFullFilename"] = previousPath,
                    ["currentWorkbookFullFilename"] = currentPath,
                    ["previousConfigurationFullFilename"] = previousConfigPath,
                    ["currentConfigurationFullFilename"] = currentConfigPath
                }
            };

            var result = await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m => m.Severity == MessageSeverity.Warning &&
                m.Text.Contains("describes no sections"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Parser drift-surfacing (#5): row drops emit messages, task still succeeds ──

    private static async Task<TaskResult> RunWithRowsAsync(
        string dir, string configJson, IReadOnlyList<ExcelRowStructure> rows)
    {
        var previousPath = Path.Combine(dir, "previous.xlsx");
        var currentPath = Path.Combine(dir, "current.xlsx");
        using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(previousPath); }
        using (var wb = new XLWorkbook()) { wb.Worksheets.Add("CLQ"); wb.SaveAs(currentPath); }

        var previousConfigPath = Path.Combine(dir, "previous-config.json");
        var currentConfigPath = Path.Combine(dir, "current-config.json");
        await File.WriteAllTextAsync(previousConfigPath, configJson);
        await File.WriteAllTextAsync(currentConfigPath, configJson);

        var structureReader = Substitute.For<IExcelStructureReader>();
        structureReader.ReadRows(Arg.Any<string>(), "CLQ").Returns(rows);

        var htmlWriter = Substitute.For<IHtmlReportWriter>();

        var ctx = new TaskExecutionContext(
            TaskId: "diff",
            InputPaths: new Dictionary<string, string>(),
            OutputPaths: new Dictionary<string, string> { ["report"] = Path.Combine(dir, "report.html") },
            Logger: NullLogger.Instance,
            WorkingDirectory: dir)
        {
            Parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["previousWorkbookFullFilename"] = previousPath,
                ["currentWorkbookFullFilename"] = currentPath,
                ["previousConfigurationFullFilename"] = previousConfigPath,
                ["currentConfigurationFullFilename"] = currentConfigPath
            }
        };

        return await MakeTask(structureReader, htmlWriter).ExecuteAsync(ctx, CancellationToken.None);
    }

    [Fact]
    public async Task ExecuteAsync_ContentOutsideAllSections_IsReportedOncePerWorkbookAsInfo()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Section covers only row 3; row 5 carries content but lies outside every range.
            var configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["2:3-3"]}""";
            var rows = new List<ExcelRowStructure>
            {
                new(2, new Dictionary<string, ExcelCellStructure> { ["C"] = new("Section A", null, null, null) }),
                new(3, new Dictionary<string, ExcelCellStructure> { ["C"] = new("1.1) What is risk?", null, null, null) }),
                new(5, new Dictionary<string, ExcelCellStructure> { ["C"] = new("Stray populated row", null, null, null) })
            };

            var result = await RunWithRowsAsync(dir, configJson, rows);

            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Info &&
                m.Text.Contains("content outside the sections (row 5)"));
            result.Messages.Should().NotContain(m => m.Severity == MessageSeverity.Warning);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_InSectionRowBlankText_EmitsError_StillSucceeds()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Section declares a question at row 2, but its text cell is blank.
            var configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["1:2-2"]}""";
            var rows = new List<ExcelRowStructure>
            {
                new(1, new Dictionary<string, ExcelCellStructure> { ["C"] = new("Section A", null, null, null) }),
                new(2, new Dictionary<string, ExcelCellStructure> { ["C"] = new("   ", null, null, null) })
            };

            var result = await RunWithRowsAsync(dir, configJson, rows);

            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error &&
                m.Text.Contains("Row 2") && m.Text.Contains("blank"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_InSectionRowMissingTextColumn_EmitsError_StillSucceeds()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Section declares a question at row 2, but the row has no text column (only D).
            var configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["1:2-2"]}""";
            var rows = new List<ExcelRowStructure>
            {
                new(1, new Dictionary<string, ExcelCellStructure> { ["C"] = new("Section A", null, null, null) }),
                new(2, new Dictionary<string, ExcelCellStructure> { ["D"] = new("answer only", null, null, null) })
            };

            var result = await RunWithRowsAsync(dir, configJson, rows);

            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error &&
                m.Text.Contains("Row 2") && m.Text.Contains("text column 'C' is absent"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Missing-row symmetry (#11): config-declared row absent from sheet → Error ──

    [Fact]
    public async Task ExecuteAsync_ConfigDeclaresRowAbsentFromSheet_EmitsError_StillSucceeds()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Section declares questions at rows 2 and 3, but the sheet only supplies row 2.
            // Row 3 is physically absent → expected-but-missing question → Error.
            var configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["1:2-3"]}""";
            var rows = new List<ExcelRowStructure>
            {
                new(1, new Dictionary<string, ExcelCellStructure> { ["C"] = new("Access Controls", null, null, null) }),
                new(2, new Dictionary<string, ExcelCellStructure> { ["C"] = new("1.1) What is risk?", null, null, null) })
            };

            var result = await RunWithRowsAsync(dir, configJson, rows);

            result.Succeeded.Should().BeTrue();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error &&
                m.Text.Contains("Row 3") &&
                m.Text.Contains("section 'Access Controls'") &&
                m.Text.Contains("absent from the sheet"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_ConfigRangeOvershootsSheet_EmitsOneErrorPerAbsentRow_StillSucceeds()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Section declares questions at rows 3–6, but the sheet ends at row 3.
            // Rows 4, 5, 6 are each absent → one Error per absent row.
            var configJson = """{"sheetName":"CLQ","textColumn":"C","inputColumn":"D","chapterRows":[],"sectionRows":["2:3-6"]}""";
            var rows = new List<ExcelRowStructure>
            {
                new(2, new Dictionary<string, ExcelCellStructure> { ["C"] = new("Section A", null, null, null) }),
                new(3, new Dictionary<string, ExcelCellStructure> { ["C"] = new("1.1) What is risk?", null, null, null) })
            };

            var result = await RunWithRowsAsync(dir, configJson, rows);

            result.Succeeded.Should().BeTrue();
            // Both previous and current workbooks use the same rows, so each absent row is
            // reported twice (once per workbook). Assert each absent row number appears.
            foreach (var absentRow in new[] { "Row 4", "Row 5", "Row 6" })
            {
                result.Messages.Should().Contain(m =>
                    m.Severity == MessageSeverity.Error &&
                    m.Text.Contains(absentRow) && m.Text.Contains("absent from the sheet"));
            }
            // Row 3 is present, so it must NOT be reported as absent.
            result.Messages.Should().NotContain(m =>
                m.Text.Contains("Row 3") && m.Text.Contains("absent from the sheet"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}

