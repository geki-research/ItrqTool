using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;

namespace ItrqTool.Tasks.Tests;

public sealed class StaticFileSinkTaskTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-static-sink-tests", Guid.NewGuid().ToString("N"));

    private static StaticFileSinkTask MakeTask() => new();

    private static TaskExecutionContext MakeCtx(
        string workDir,
        string? inputPath,
        string? destinationFolder,
        string? destinationFileName)
    {
        var inputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (inputPath is not null)
            inputs["input"] = inputPath;

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (destinationFolder is not null)
            parameters["destinationFolder"] = destinationFolder;
        if (destinationFileName is not null)
            parameters["destinationFileName"] = destinationFileName;

        return new TaskExecutionContext(
            TaskId: "sink",
            InputPaths: inputs,
            OutputPaths: new Dictionary<string, string>(),
            Logger: NullLogger.Instance,
            WorkingDirectory: workDir)
        {
            Parameters = parameters
        };
    }

    // ── happy path: file is copied verbatim to destinationFolder/destinationFileName ──

    [Fact]
    public async Task ExecuteAsync_ValidInput_CopiesFileToDestination()
    {
        var workDir = TestWorkDir();
        var destDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(destDir);
        try
        {
            var inputFile = Path.Combine(workDir, "input.xlsx");
            var content = new byte[] { 1, 2, 3, 4, 5 };
            await File.WriteAllBytesAsync(inputFile, content);

            var ctx = MakeCtx(workDir, inputFile, destDir, "final.xlsx");
            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            var dest = Path.Combine(destDir, "final.xlsx");
            File.Exists(dest).Should().BeTrue();
            (await File.ReadAllBytesAsync(dest)).Should().Equal(content);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task ExecuteAsync_DestinationIsAnEarlierTasksFile_FailsAndLeavesItAlone()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var inputFile = Path.Combine(workDir, "b.txt");
            var taken = Path.Combine(workDir, "a.txt");
            File.WriteAllText(inputFile, "b");
            File.WriteAllText(taken, "a");
            var ctx = MakeCtx(workDir, inputFile, workDir, "A.txt") with
            {
                TakenOutputPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    { [taken] = "load-a", [inputFile] = "load-b" },
            };

            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
                .Which.Text.Should().Contain("'load-a'");
            File.ReadAllText(taken).Should().Be("a");
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    // ── creates missing destination folder ───────────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_MissingDestinationFolder_CreatesItAndPlacesFile()
    {
        var workDir = TestWorkDir();
        var destDir = TestWorkDir(); // not created
        Directory.CreateDirectory(workDir);
        try
        {
            var inputFile = Path.Combine(workDir, "data.json");
            await File.WriteAllTextAsync(inputFile, "{\"ok\":true}");

            var ctx = MakeCtx(workDir, inputFile, destDir, "data.json");
            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            Directory.Exists(destDir).Should().BeTrue();
            File.Exists(Path.Combine(destDir, "data.json")).Should().BeTrue();
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destDir, recursive: true); } catch (IOException) { }
        }
    }

    // ── overwrite: existing destination file is replaced ─────────────────────────

    [Fact]
    public async Task ExecuteAsync_ExistingDestinationFile_IsOverwritten()
    {
        var workDir = TestWorkDir();
        var destDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(destDir);
        try
        {
            var destFile = Path.Combine(destDir, "out.xlsx");
            await File.WriteAllTextAsync(destFile, "old content");

            var inputFile = Path.Combine(workDir, "new.xlsx");
            await File.WriteAllTextAsync(inputFile, "new content");

            var ctx = MakeCtx(workDir, inputFile, destDir, "out.xlsx");
            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeTrue();
            (await File.ReadAllTextAsync(destFile)).Should().Be("new content");
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destDir, recursive: true); } catch (IOException) { }
        }
    }

    // ── failure: missing input key ────────────────────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_MissingInputKey_FailsWithError()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var ctx = MakeCtx(workDir, inputPath: null, destinationFolder: workDir, destinationFileName: "out.xlsx");
            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains("input"));
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    // ── failure: missing destinationFolder param ──────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_MissingDestinationFolderParam_FailsWithError()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var inputFile = Path.Combine(workDir, "input.xlsx");
            await File.WriteAllTextAsync(inputFile, "data");

            var ctx = MakeCtx(workDir, inputFile, destinationFolder: null, destinationFileName: "out.xlsx");
            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains("destinationFolder"));
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    // ── failure: missing destinationFileName param ────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_MissingDestinationFileNameParam_FailsWithError()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var inputFile = Path.Combine(workDir, "input.xlsx");
            await File.WriteAllTextAsync(inputFile, "data");

            var ctx = MakeCtx(workDir, inputFile, destinationFolder: workDir, destinationFileName: null);
            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains("destinationFileName"));
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    // ── failure: input file does not exist on disk ────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_InputFileNotFound_FailsWithErrorNamingPath()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var ghost = Path.Combine(workDir, "ghost.xlsx");

            var ctx = MakeCtx(workDir, ghost, destinationFolder: workDir, destinationFileName: "out.xlsx");
            var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains(ghost));
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    // ── cancellation propagates ───────────────────────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        var workDir = TestWorkDir();
        var destDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(destDir);
        try
        {
            var inputFile = Path.Combine(workDir, "input.xlsx");
            await File.WriteAllTextAsync(inputFile, "{}");
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var ctx = MakeCtx(workDir, inputFile, destDir, "out.xlsx");
            Func<Task> act = () => MakeTask().ExecuteAsync(ctx, cts.Token);
            await act.Should().ThrowAsync<OperationCanceledException>();
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destDir, recursive: true); } catch (IOException) { }
        }
    }

    // ── placeholders in destinationFileName ─────────────────────────────────

    private static readonly DateTime PinnedLastWrite = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Local);

    private static async Task<(TaskResult Result, string DestDir)> RunWithFileName(
        string workDir, string destinationFileName, DateTime? creationTime = null)
    {
        var destDir = Path.Combine(workDir, "dest");
        var inputFile = Path.Combine(workDir, "injected.xlsx");
        await File.WriteAllTextAsync(inputFile, "payload");
        if (creationTime is not null)
            File.SetCreationTime(inputFile, creationTime.Value);
        File.SetLastWriteTime(inputFile, PinnedLastWrite);

        var ctx = MakeCtx(workDir, inputFile, destDir, destinationFileName);
        var result = await MakeTask().ExecuteAsync(ctx, CancellationToken.None);
        return (result, destDir);
    }

    [Fact]
    public async Task ExecuteAsync_TimestampPlaceholder_ReplacedWithInputLastWriteTime()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(workDir, "out_[[lastModifiedTimestamp]].xlsx");

            result.Succeeded.Should().BeTrue();
            var dest = Path.Combine(destDir, "out_20260304-050607.xlsx");
            File.Exists(dest).Should().BeTrue();
            (await File.ReadAllTextAsync(dest)).Should().Be("payload");
            result.Messages.Should().ContainSingle(m =>
                m.Severity == MessageSeverity.Info
                && m.Text.Contains(dest)
                && m.Text.Contains("2026-03-04 05:06:07"));
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_TwoTimestampPlaceholders_BothReplaced()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(workDir, "[[lastModifiedTimestamp]]_out_[[lastModifiedTimestamp]].xlsx");

            result.Succeeded.Should().BeTrue();
            File.Exists(Path.Combine(destDir, "20260304-050607_out_20260304-050607.xlsx")).Should().BeTrue();
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_TimestampPlaceholder_MatchedCaseInsensitively()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(workDir, "out_[[LastModifiedTimeStamp]].xlsx");

            result.Succeeded.Should().BeTrue();
            File.Exists(Path.Combine(destDir, "out_20260304-050607.xlsx")).Should().BeTrue();
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_TimestampPlaceholder_UsesLastWriteNotCreationTime()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(
                workDir, "out_[[lastModifiedTimestamp]].xlsx", creationTime: new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Local));

            result.Succeeded.Should().BeTrue();
            Directory.GetFiles(destDir).Select(Path.GetFileName)
                .Should().Equal("out_20260304-050607.xlsx");
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_UnknownPlaceholder_FailsAndWritesNothing()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(workDir, "out_[[date]].xlsx");

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains("[[date]]"));
            Directory.Exists(destDir).Should().BeFalse("nothing is placed when the file name is rejected");
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_MalformedPlaceholder_FailsAndWritesNothing()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(workDir, "out_[[timestamp.xlsx");

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().Contain(m =>
                m.Severity == MessageSeverity.Error && m.Text.Contains("out_[[timestamp.xlsx"));
            Directory.Exists(destDir).Should().BeFalse("nothing is placed when the file name is rejected");
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_FormerTimestampPlaceholder_FailsWithRenamedMessage()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(workDir, "out_[[timestamp]].xlsx");

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
                .Which.Text.Should().Be(
                    "[[timestamp]] in destinationFileName was renamed to [[lastModifiedTimestamp]]; " +
                    "please update the workflow file.");
            Directory.Exists(destDir).Should().BeFalse("nothing is placed when the file name is rejected");
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_FileNameInclExt_KeepsInputName()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(workDir, "[[fileNameInclExt]]");

            result.Succeeded.Should().BeTrue();
            Directory.GetFiles(destDir).Select(Path.GetFileName).Should().Equal("injected.xlsx");
            result.Messages.Should().ContainSingle()
                .Which.Text.Should().NotContain("timestamp", "no timestamp was used");
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_FileNameExclExt_CombinesWithTextAndTimestamp_CaseInsensitively()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, destDir) = await RunWithFileName(
                workDir, "[[FILENAMEEXCLEXT]]_final_[[lastModifiedTimestamp]].xlsx");

            result.Succeeded.Should().BeTrue();
            Directory.GetFiles(destDir).Select(Path.GetFileName)
                .Should().Equal("injected_final_20260304-050607.xlsx");
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public async Task ExecuteAsync_UnknownPlaceholder_MessageListsSupportedPlaceholders()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        try
        {
            var (result, _) = await RunWithFileName(workDir, "[[sourceFileName]]");

            result.Succeeded.Should().BeFalse();
            result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
                .Which.Text.Should().Be(
                    "Unknown placeholder [[sourceFileName]] in destinationFileName. " +
                    "Supported: [[fileNameInclExt]], [[fileNameExclExt]], [[lastModifiedTimestamp]].");
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }

    // ── the delivered file is replaced only by a complete copy ────────────────

    private static async Task<(TaskResult Result, string[] Files, string Content)> RunOver(
        Func<string, string, IDisposable> disturb, long size = 400_000)
    {
        var workDir = TestWorkDir();
        var destDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(destDir);
        try
        {
            var input = Path.Combine(workDir, "in.xlsx");
            await File.WriteAllBytesAsync(input, new byte[size]);
            var delivered = Path.Combine(destDir, "out.xlsx");
            await File.WriteAllTextAsync(delivered, "earlier run");

            TaskResult result;
            using (disturb(input, delivered))
                result = await MakeTask().ExecuteAsync(MakeCtx(workDir, input, destDir, "out.xlsx"), CancellationToken.None);
            return (result, Directory.GetFiles(destDir).Select(f => Path.GetFileName(f)!).ToArray(), await File.ReadAllTextAsync(delivered));
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
            try { Directory.Delete(destDir, recursive: true); } catch (IOException) { }
        }
    }

    // A locked region of the input stands in for a network share that fails midway.
    [Fact]
    public async Task ExecuteAsync_CopyFailsMidway_KeepsTheDeliveredFile_AndLeavesNoRest()
    {
        var (result, files, content) = await RunOver((input, _) =>
        {
            var holder = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
#pragma warning disable CA1416 // Windows-only tool
            holder.Lock(300_000, 1_000);
#pragma warning restore CA1416
            return holder;
        });

        result.Succeeded.Should().BeFalse();
        files.Should().Equal("out.xlsx");
        content.Should().Be("earlier run");
    }

    [Fact]
    public async Task ExecuteAsync_DeliveredFileIsOpen_FailsAndLeavesNoRest()
    {
        var (result, files, content) = await RunOver((_, delivered) =>
            new FileStream(delivered, FileMode.Open, FileAccess.ReadWrite, FileShare.None), size: 10);

        result.Succeeded.Should().BeFalse();
        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().Contain("out.xlsx can't be replaced, probably because another program such as Excel has it open.");
        files.Should().Equal("out.xlsx");
        content.Should().Be("earlier run");
    }

    private sealed class Undo(Action undo) : IDisposable { public void Dispose() => undo(); }

    [Fact]
    public async Task ExecuteAsync_DeliveredFileIsWriteProtected_SaysSo()
    {
        var (result, files, content) = await RunOver((_, delivered) =>
        {
            File.SetAttributes(delivered, FileAttributes.ReadOnly);
            return new Undo(() => File.SetAttributes(delivered, FileAttributes.Normal));
        }, size: 10);

        result.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().EndWith("out.xlsx can't be replaced because it is write-protected.");
        files.Should().Equal("out.xlsx");
        content.Should().Be("earlier run");
    }
}
