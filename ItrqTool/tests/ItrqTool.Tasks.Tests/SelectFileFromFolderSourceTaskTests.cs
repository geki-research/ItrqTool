using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;

namespace ItrqTool.Tasks.Tests;

public sealed class SelectFileFromFolderSourceTaskTests : IDisposable
{
    private readonly string _root =
        Path.Combine(Path.GetTempPath(), "ItrqTool-select-source-tests", Guid.NewGuid().ToString("N"));

    private string SourceDir => Path.Combine(_root, "source");
    private string WorkDir => Path.Combine(_root, "work");

    public SelectFileFromFolderSourceTaskTests()
    {
        Directory.CreateDirectory(SourceDir);
        Directory.CreateDirectory(WorkDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static SelectFileFromFolderSourceTask MakeTask() => new();

    /// <summary>Writes files whose content is their own name, so a copy shows which file was taken.</summary>
    private void Seed(params string[] names)
    {
        foreach (var name in names)
            File.WriteAllText(Path.Combine(SourceDir, name), name);
    }

    private TaskExecutionContext MakeCtx(
        string outputName = "out.xlsx",
        string? sourceFolder = null,
        string? extension = "xlsx",
        string? sortOrder = "ascending",
        string? rank = null)
    {
        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        parameters["sourceFolder"] = sourceFolder ?? SourceDir;
        if (extension is not null) parameters["extension"] = extension;
        if (sortOrder is not null) parameters["sortOrder"] = sortOrder;
        if (rank is not null) parameters["rank"] = rank;

        return new TaskExecutionContext(
            TaskId: "select",
            InputPaths: new Dictionary<string, string>(),
            OutputPaths: new Dictionary<string, string> { ["output"] = Path.Combine(WorkDir, outputName) },
            Logger: NullLogger.Instance,
            WorkingDirectory: WorkDir)
        {
            Parameters = parameters
        };
    }

    private TaskExecutionContext WithoutParameter(TaskExecutionContext ctx, string key)
    {
        var parameters = new Dictionary<string, string>(ctx.Parameters, StringComparer.OrdinalIgnoreCase);
        parameters.Remove(key);
        return ctx with { Parameters = parameters };
    }

    private async Task<string> RunAndReadOutput(TaskExecutionContext ctx)
    {
        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);
        result.Succeeded.Should().BeTrue(because: string.Join(" | ", result.Messages.Select(m => m.Text)));
        var outputPath = result.ProducedOutputPaths?["output"] ?? ctx.OutputPaths["output"];
        return await File.ReadAllTextAsync(outputPath);
    }

    private async Task<TaskResult> RunExpectingFailure(TaskExecutionContext ctx, string expectedText)
    {
        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);
        result.Succeeded.Should().BeFalse();
        result.Messages.Should().Contain(m =>
            m.Severity == MessageSeverity.Error && m.Text.Contains(expectedText, StringComparison.Ordinal));
        Directory.EnumerateFileSystemEntries(WorkDir).Should().BeEmpty(because: "a failed selection writes nothing");
        return result;
    }

    // ── selection: order and rank ────────────────────────────────────────────

    [Fact]
    public async Task Ascending_TakesFirstByName()
    {
        Seed("b_2026.xlsx", "a_2025.xlsx", "c_2027.xlsx");
        (await RunAndReadOutput(MakeCtx(sortOrder: "ascending"))).Should().Be("a_2025.xlsx");
    }

    [Fact]
    public async Task Descending_TakesLastByName()
    {
        Seed("b_2026.xlsx", "a_2025.xlsx", "c_2027.xlsx");
        (await RunAndReadOutput(MakeCtx(sortOrder: "descending"))).Should().Be("c_2027.xlsx");
    }

    [Theory]
    [InlineData("Ascending")]
    [InlineData("DESCENDING")]
    public async Task SortOrder_IsCaseInsensitive(string sortOrder)
    {
        Seed("a.xlsx", "b.xlsx");
        var expected = sortOrder.Equals("Ascending", StringComparison.Ordinal) ? "a.xlsx" : "b.xlsx";
        (await RunAndReadOutput(MakeCtx(sortOrder: sortOrder))).Should().Be(expected);
    }

    [Theory]
    [InlineData("ascending", "b.xlsx")]
    [InlineData("descending", "c.xlsx")]
    public async Task Rank2_TakesSecondInOrder(string sortOrder, string expected)
    {
        Seed("a.xlsx", "b.xlsx", "c.xlsx", "d.xlsx");
        (await RunAndReadOutput(MakeCtx(sortOrder: sortOrder, rank: "2"))).Should().Be(expected);
    }

    [Fact]
    public async Task Rank2Descending_TakesTheFileBeforeTheNewest()
    {
        Seed("resp_2024.xlsx", "resp_2025.xlsx", "resp_2026.xlsx", "resp_2023.xlsx");
        (await RunAndReadOutput(MakeCtx(sortOrder: "descending", rank: "2"))).Should().Be("resp_2025.xlsx");
    }

    [Fact]
    public async Task RankEqualToCandidateCount_TakesLastInOrder()
    {
        Seed("a.xlsx", "b.xlsx", "c.xlsx");
        (await RunAndReadOutput(MakeCtx(sortOrder: "descending", rank: "3"))).Should().Be("a.xlsx");
    }

    [Fact]
    public async Task RankAboveCandidateCount_FailsNamingTheCandidates()
    {
        Seed("a.xlsx", "b.xlsx");
        var result = await RunExpectingFailure(MakeCtx(sortOrder: "descending", rank: "3"),
            "rank 3 requested but only 2 *.xlsx files");
        result.Messages.Should().Contain(m => m.Text.Contains("descending by name: b.xlsx, a.xlsx"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1.5")]
    [InlineData("abc")]
    [InlineData(" 1")]
    [InlineData("")]
    public async Task InvalidRank_Fails(string rank)
    {
        Seed("a.xlsx");
        await RunExpectingFailure(MakeCtx(rank: rank), "Invalid rank");
    }

    [Fact]
    public async Task Sorting_IsOrdinalIgnoreCase()
    {
        // Ordinal: digits < letters; ignore case: "B" sorts with "b", after "a".
        Seed("B.xlsx", "a.xlsx", "10.xlsx", "9.xlsx");
        var ascending = new[] { "10.xlsx", "9.xlsx", "a.xlsx", "B.xlsx" };
        for (var i = 0; i < ascending.Length; i++)
        {
            File.Delete(Path.Combine(WorkDir, "out.xlsx"));
            (await RunAndReadOutput(MakeCtx(rank: (i + 1).ToString()))).Should().Be(ascending[i]);
        }
    }

    // ── selection: which files count ─────────────────────────────────────────

    [Fact]
    public async Task Extension_XlsDoesNotMatchXlsx()
    {
        Seed("a.xlsx", "b.xls");
        (await RunAndReadOutput(MakeCtx(extension: "xls"))).Should().Be("b.xls");
    }

    [Theory]
    [InlineData("xlsx")]
    [InlineData(".xlsx")]
    [InlineData("XLSX")]
    [InlineData(".XlSx")]
    public async Task Extension_WithOrWithoutDot_CaseInsensitive(string extension)
    {
        Seed("a.json", "b.XLSX", "c.txt");
        (await RunAndReadOutput(MakeCtx(extension: extension))).Should().Be("b.XLSX");
    }

    [Theory]
    [InlineData(".")]
    [InlineData("*.xlsx")]
    [InlineData("tar.gz")]
    [InlineData("xl/sx")]
    public async Task InvalidExtension_Fails(string extension)
    {
        Seed("a.xlsx");
        await RunExpectingFailure(MakeCtx(extension: extension), "Invalid extension");
    }

    [Fact]
    public async Task ExcelOwnerAndHiddenFiles_AreSkippedAndNamed()
    {
        Seed("a.xlsx", "~$z.xlsx", "y.xlsx");
        File.SetAttributes(Path.Combine(SourceDir, "y.xlsx"), FileAttributes.Hidden);

        var ctx = MakeCtx(sortOrder: "descending");
        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        (await File.ReadAllTextAsync(ctx.OutputPaths["output"])).Should().Be("a.xlsx");
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Info)
            .Which.Text.Should().Contain("rank 1 of 1 *.xlsx file in")
            .And.Contain("skipped (Excel owner, hidden or system file): y.xlsx, ~$z.xlsx");
    }

    [Fact]
    public async Task Subfolders_AreIgnored()
    {
        Seed("a.xlsx");
        var sub = Path.Combine(SourceDir, "z-sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "z.xlsx"), "z.xlsx");

        (await RunAndReadOutput(MakeCtx(sortOrder: "descending"))).Should().Be("a.xlsx");
    }

    [Fact]
    public async Task NoMatchingFile_Fails()
    {
        Seed("a.json", "~$b.xlsx");
        await RunExpectingFailure(MakeCtx(), "No *.xlsx file in");
    }

    // ── output name ──────────────────────────────────────────────────────────

    // The unit returned its file under the same name in both years; the earlier task's copy must survive.
    [Fact]
    public async Task PickedNameOfAnEarlierTask_FailsAndLeavesItsFileAlone()
    {
        Seed("Unit A.xlsx");
        var taken = Path.Combine(WorkDir, "unit a.xlsx");
        File.WriteAllText(taken, "this year");
        var ctx = MakeCtx(outputName: "[[fileNameInclExt]]") with
        {
            TakenOutputPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [taken] = "load-current" },
        };

        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().Contain("\"Unit A.xlsx\"").And.Contain("'select'").And.Contain("'load-current'");
        File.ReadAllText(taken).Should().Be("this year");
    }

    [Fact]
    public async Task Placeholder_KeepsSourceNameAndReportsProducedPath()
    {
        Seed("a.xlsx", "resp_2026.xlsx");
        var ctx = MakeCtx(outputName: "[[fileNameInclExt]]", sortOrder: "descending");

        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        var expected = Path.Combine(WorkDir, "resp_2026.xlsx");
        result.ProducedOutputPaths.Should().NotBeNull();
        result.ProducedOutputPaths!["output"].Should().Be(expected);
        (await File.ReadAllTextAsync(expected)).Should().Be("resp_2026.xlsx");
        Directory.GetFiles(WorkDir).Should().ContainSingle();
    }

    [Fact]
    public async Task Placeholder_NameIsCaseInsensitiveAndMayBeEmbedded()
    {
        Seed("resp.xlsx");
        var ctx = MakeCtx(outputName: "prev_[[FILENAMEINCLEXT]]");

        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.ProducedOutputPaths!["output"].Should().Be(Path.Combine(WorkDir, "prev_resp.xlsx"));
        File.Exists(Path.Combine(WorkDir, "prev_resp.xlsx")).Should().BeTrue();
    }

    [Fact]
    public async Task FileNameExclExt_KeepsNameWithoutExtension()
    {
        Seed("resp.xlsx");
        var ctx = MakeCtx(outputName: "[[fileNameExclExt]]_prev.xlsx");

        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.ProducedOutputPaths!["output"].Should().Be(Path.Combine(WorkDir, "resp_prev.xlsx"));
        (await File.ReadAllTextAsync(Path.Combine(WorkDir, "resp_prev.xlsx"))).Should().Be("resp.xlsx");
    }

    [Fact]
    public async Task FixedName_RenamesAndReportsNothing()
    {
        Seed("resp.xlsx");
        var ctx = MakeCtx(outputName: "current_response.xlsx");

        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.ProducedOutputPaths.Should().BeNull();
        (await File.ReadAllTextAsync(Path.Combine(WorkDir, "current_response.xlsx"))).Should().Be("resp.xlsx");
        result.Messages.Should().ContainSingle().Which.Text.Should().EndWith("→ current_response.xlsx.");
    }

    [Fact]
    public async Task UnknownPlaceholder_Fails()
    {
        Seed("resp.xlsx");
        await RunExpectingFailure(MakeCtx(outputName: "[[sourceFileName]].xlsx"),
            "The output file name \"[[sourceFileName]].xlsx\" holds a placeholder this task does not fill in. " +
            "Supported: [[fileNameInclExt]], [[fileNameExclExt]].");
    }

    [Theory]
    [InlineData("[[fileNameInclExt]")]
    [InlineData("x]]_[[fileNameInclExt]]")]
    public async Task MalformedPlaceholder_Fails(string outputName)
    {
        Seed("resp.xlsx");
        await RunExpectingFailure(MakeCtx(outputName: outputName), "holds a placeholder this task does not fill in");
    }

    // ── parameters and folder ────────────────────────────────────────────────

    [Theory]
    [InlineData("sourceFolder")]
    [InlineData("extension")]
    [InlineData("sortOrder")]
    public async Task MissingRequiredParameter_Fails(string key)
    {
        Seed("a.xlsx");
        await RunExpectingFailure(WithoutParameter(MakeCtx(), key), $"Required parameter missing or empty: {key}.");
    }

    [Theory]
    [InlineData("extension")]
    [InlineData("sortOrder")]
    public async Task EmptyRequiredParameter_Fails(string key)
    {
        Seed("a.xlsx");
        var ctx = key == "extension" ? MakeCtx(extension: "") : MakeCtx(sortOrder: "");
        await RunExpectingFailure(ctx, $"Required parameter missing or empty: {key}.");
    }

    [Fact]
    public async Task InvalidSortOrder_Fails()
    {
        Seed("a.xlsx");
        await RunExpectingFailure(MakeCtx(sortOrder: "newest"), "Invalid sortOrder \"newest\": use ascending or descending.");
    }

    [Fact]
    public async Task SourceFolderNotFound_Fails()
    {
        await RunExpectingFailure(MakeCtx(sourceFolder: Path.Combine(_root, "missing")), "Source folder not found");
    }

    [Fact]
    public async Task RelativeSourceFolder_ResolvesAgainstBaseDirectory()
    {
        var relative = Path.Combine("select-source-tests", Guid.NewGuid().ToString("N"));
        var absolute = Path.Combine(AppContext.BaseDirectory, relative);
        Directory.CreateDirectory(absolute);
        try
        {
            File.WriteAllText(Path.Combine(absolute, "rel.xlsx"), "rel.xlsx");
            (await RunAndReadOutput(MakeCtx(sourceFolder: relative))).Should().Be("rel.xlsx");
        }
        finally { try { Directory.Delete(absolute, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task CancelledToken_ThrowsOperationCanceledException()
    {
        Seed("a.xlsx");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = () => MakeTask().ExecuteAsync(MakeCtx(), cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
