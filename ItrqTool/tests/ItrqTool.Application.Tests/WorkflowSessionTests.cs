using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;

namespace ItrqTool.Application.Tests;

public sealed class WorkflowSessionTests
{
    // ── helpers ────────────────────────────────────────────────────────────────

    private static TaskResult SuccessResult() => new(
        Succeeded: true,
        Messages: new[] { new TaskMessage(MessageSeverity.Info, "ok", DateTimeOffset.Now) },
        Duration: TimeSpan.FromMilliseconds(1));

    private static TaskResult FailResult() => new(
        Succeeded: false,
        Messages: new[] { new TaskMessage(MessageSeverity.Error, "fail", DateTimeOffset.Now) },
        Duration: TimeSpan.FromMilliseconds(1));

    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-tests", Guid.NewGuid().ToString("N"));

    // ── tests ──────────────────────────────────────────────────────────────────

    [Fact]
    public void InitialStatus_IsReadyToRun()
    {
        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "a.txt" });
        var def = new WorkflowDefinition("wf", "WF", null, [node]);
        var workDir = TestWorkDir();

        var session = new WorkflowSession(
            def, Substitute.For<ITaskRegistry>(), workDir,
            NullLogger<WorkflowSession>.Instance);

        session.Status.Should().Be(WorkflowSessionStatus.ReadyToRun);
        session.CurrentIndex.Should().Be(0);
    }

    [Fact]
    public async Task RunCurrentTask_SetsStatusToRunning_ThenAwaitingReview()
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "a.txt" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("a", "out") },
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [a, b]);
        var workDir = TestWorkDir();

        WorkflowSession? session = null;
        WorkflowSessionStatus? observedStatus = null;

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                observedStatus = session!.Status;
                return Task.FromResult(SuccessResult());
            });

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);

        session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);

        try
        {
            await session.RunCurrentTaskAsync();

            observedStatus.Should().Be(WorkflowSessionStatus.Running);
            session.Status.Should().Be(WorkflowSessionStatus.AwaitingReview);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_SetsStatusToFailed_WhenTaskReturnsFailed()
    {
        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [node]);
        var workDir = TestWorkDir();

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(FailResult()));

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);

        try
        {
            var result = await session.RunCurrentTaskAsync();

            session.Status.Should().Be(WorkflowSessionStatus.Failed);
            session.CurrentIndex.Should().Be(0);
            session.GetResult(0).Should().BeSameAs(result);
            result.Succeeded.Should().BeFalse();
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_SetsStatusToCompleted_AfterLastTask()
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "a.txt" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("a", "out") },
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [a, b]);
        var workDir = TestWorkDir();

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(SuccessResult()));

        var taskB = Substitute.For<IWorkflowTask>();
        taskB.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(SuccessResult()));

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);
        registry.FindTask("TypeB").Returns(taskB);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);

        try
        {
            await session.RunCurrentTaskAsync();
            session.Status.Should().Be(WorkflowSessionStatus.AwaitingReview);
            session.CurrentIndex.Should().Be(1);

            await session.RunCurrentTaskAsync();
            session.Status.Should().Be(WorkflowSessionStatus.Completed);
            session.CurrentIndex.Should().Be(2);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_PropagatesInputPaths_FromUpstreamOutputs()
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["data"] = "a_out.csv" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef> { ["src"] = new TaskOutputRef("a", "data") },
            new Dictionary<string, string> { ["result"] = "b_out.csv" });
        var def = new WorkflowDefinition("wf", "WF", null, [a, b]);
        var workDir = TestWorkDir();

        TaskExecutionContext? capturedContext = null;

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(SuccessResult()));

        var taskB = Substitute.For<IWorkflowTask>();
        taskB.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                capturedContext = ci.ArgAt<TaskExecutionContext>(0);
                return Task.FromResult(SuccessResult());
            });

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);
        registry.FindTask("TypeB").Returns(taskB);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);

        try
        {
            await session.RunCurrentTaskAsync();
            await session.RunCurrentTaskAsync();

            capturedContext.Should().NotBeNull();
            capturedContext!.InputPaths["src"].Should().Be(
                Path.Combine(workDir, "a_out.csv"));
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_PlacesOutputs_InWorkingDirectory()
    {
        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["result"] = "out.txt" });
        var def = new WorkflowDefinition("wf", "WF", null, [node]);
        var workDir = TestWorkDir();

        TaskExecutionContext? capturedContext = null;

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                capturedContext = ci.ArgAt<TaskExecutionContext>(0);
                return Task.FromResult(SuccessResult());
            });

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);

        try
        {
            await session.RunCurrentTaskAsync();

            capturedContext.Should().NotBeNull();
            capturedContext!.OutputPaths["result"].Should().Be(Path.Combine(workDir, "out.txt"));
            Directory.Exists(workDir).Should().BeTrue();
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_WipesWorkingDirectory_OnFirstExecution()
    {
        var workDir = Path.Combine(Path.GetTempPath(), "ItrqTool-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);
        File.WriteAllText(Path.Combine(workDir, "stale.txt"), "stale content");

        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "fresh.txt" });
        var def = new WorkflowDefinition("wf", "WF", null, [node]);

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var ctx = ci.ArgAt<TaskExecutionContext>(0);
                File.WriteAllText(ctx.OutputPaths["out"], "fresh");
                return Task.FromResult(SuccessResult());
            });

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);

        try
        {
            await session.RunCurrentTaskAsync();

            File.Exists(Path.Combine(workDir, "stale.txt")).Should().BeFalse();
            File.Exists(Path.Combine(workDir, "fresh.txt")).Should().BeTrue();
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_PassesNodeParameters_ToContext()
    {
        var nodeParameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            { ["key"] = "value" };
        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string>())
        {
            Parameters = nodeParameters
        };
        var def = new WorkflowDefinition("wf", "WF", null, [node]);
        var workDir = TestWorkDir();

        TaskExecutionContext? capturedContext = null;

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                capturedContext = ci.ArgAt<TaskExecutionContext>(0);
                return Task.FromResult(SuccessResult());
            });

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);

        try
        {
            await session.RunCurrentTaskAsync();

            capturedContext.Should().NotBeNull();
            capturedContext!.WorkingDirectory.Should().Be(workDir);
            capturedContext.Parameters["key"].Should().Be("value");
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_PropagatesCancellation()
    {
        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [node]);
        var workDir = TestWorkDir();

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<TaskResult>(new CancellationToken(canceled: true)));

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);
        var cts = new CancellationTokenSource();
        cts.Cancel();

        try
        {
            var act = async () => await session.RunCurrentTaskAsync(cts.Token);

            await act.Should().ThrowAsync<OperationCanceledException>();
            session.Status.Should().Be(WorkflowSessionStatus.ReadyToRun);
            session.CurrentIndex.Should().Be(0);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    // ── produced output paths (a task that names an output at run time) ──────────

    /// <summary>
    /// Runs a two-node workflow: "a" declares outputs "data" (a_[[fileNameInclExt]].csv) and "log" (a.log) and returns
    /// <paramref name="produced"/>; "b" reads both. Returns the status after "a", the result of "a",
    /// and the input paths "b" saw (null when "b" did not run).
    /// </summary>
    private static async Task<(WorkflowSessionStatus AfterA, TaskResult ResultA, IReadOnlyDictionary<string, string>? InputsOfB)>
        RunWithProducedPaths(Func<string, IReadOnlyDictionary<string, string>> produced)
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["data"] = "a_[[fileNameInclExt]].csv", ["log"] = "a.log" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef>
            {
                ["src"] = new TaskOutputRef("a", "data"),
                ["log"] = new TaskOutputRef("a", "log"),
            },
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [a, b]);
        var workDir = TestWorkDir();

        IReadOnlyDictionary<string, string>? inputsOfB = null;

        var taskA = Substitute.For<IWorkflowTask>();
        taskA.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(SuccessResult() with { ProducedOutputPaths = produced(workDir) }));

        var taskB = Substitute.For<IWorkflowTask>();
        taskB.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                inputsOfB = ci.ArgAt<TaskExecutionContext>(0).InputPaths;
                return Task.FromResult(SuccessResult());
            });

        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(taskA);
        registry.FindTask("TypeB").Returns(taskB);

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance);
        try
        {
            var resultA = await session.RunCurrentTaskAsync();
            var afterA = session.Status;
            if (afterA == WorkflowSessionStatus.AwaitingReview)
                await session.RunCurrentTaskAsync();
            return (afterA, resultA, inputsOfB);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task RunCurrentTask_ProducedOutputPath_IsWhatDownstreamReceives()
    {
        string? workDir = null;
        var (afterA, _, inputsOfB) = await RunWithProducedPaths(wd =>
        {
            workDir = wd;
            return new Dictionary<string, string> { ["data"] = Path.Combine(wd, "a_2026.csv") };
        });

        afterA.Should().Be(WorkflowSessionStatus.AwaitingReview);
        inputsOfB.Should().NotBeNull();
        inputsOfB!["src"].Should().Be(Path.Combine(workDir!, "a_2026.csv"));
        inputsOfB["log"].Should().Be(Path.Combine(workDir!, "a.log"),
            because: "an output the task does not report keeps its declared path");
    }

    [Fact]
    public async Task RunCurrentTask_ProducedOutputPath_ForUndeclaredKey_Fails()
    {
        var (afterA, resultA, inputsOfB) = await RunWithProducedPaths(wd =>
            new Dictionary<string, string> { ["other"] = Path.Combine(wd, "x.csv") });

        afterA.Should().Be(WorkflowSessionStatus.Failed);
        inputsOfB.Should().BeNull();
        resultA.Succeeded.Should().BeFalse();
        resultA.Messages.Should().Contain(m => m.Severity == MessageSeverity.Info && m.Text == "ok",
            because: "the task's own messages stay visible");
        resultA.Messages.Should().Contain(m =>
            m.Severity == MessageSeverity.Error && m.Text.Contains("output 'other', which the workflow does not declare"));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("sub")]
    public async Task RunCurrentTask_ProducedOutputPath_NotDirectlyInWorkingDirectory_Fails(string folder)
    {
        var (afterA, resultA, inputsOfB) = await RunWithProducedPaths(wd =>
            new Dictionary<string, string> { ["data"] = Path.Combine(wd, folder, "a.csv") });

        afterA.Should().Be(WorkflowSessionStatus.Failed);
        inputsOfB.Should().BeNull();
        resultA.Messages.Should().Contain(m =>
            m.Severity == MessageSeverity.Error && m.Text.Contains("is not a file directly in the working directory"));
    }

    [Fact]
    public async Task RunCurrentTask_ProducedOutputPath_Empty_Fails()
    {
        var (afterA, resultA, _) = await RunWithProducedPaths(_ =>
            new Dictionary<string, string> { ["data"] = "" });

        afterA.Should().Be(WorkflowSessionStatus.Failed);
        resultA.Messages.Should().Contain(m =>
            m.Severity == MessageSeverity.Error && m.Text.Contains("reported an empty path for output 'data'"));
    }

    // ── output-name placeholders filled in by the session ──────────────────────

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 12, 17, 14, 30, 5, TimeSpan.Zero));

    /// <summary>
    /// Runs every node in order with stub tasks; <paramref name="resultOf"/> gives each task's result.
    /// Returns the contexts the tasks received, the session, and its working directory (deleted afterwards).
    /// </summary>
    private static async Task<(Dictionary<string, TaskExecutionContext> Contexts, WorkflowSessionStatus Status, TaskResult? Last)>
        RunAll(IReadOnlyList<TaskNode> nodes, Func<TaskExecutionContext, TaskResult> resultOf, string? workDir = null)
    {
        var def = new WorkflowDefinition("wf", "WF", null, nodes);
        workDir ??= TestWorkDir();
        var contexts = new Dictionary<string, TaskExecutionContext>();

        var registry = Substitute.For<ITaskRegistry>();
        foreach (var node in nodes)
        {
            var task = Substitute.For<IWorkflowTask>();
            task.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    var ctx = ci.ArgAt<TaskExecutionContext>(0);
                    contexts[ctx.TaskId] = ctx;
                    return Task.FromResult(resultOf(ctx));
                });
            registry.FindTask(node.TaskType).Returns(task);
        }

        var session = new WorkflowSession(def, registry, workDir, NullLogger<WorkflowSession>.Instance, Clock);
        try
        {
            TaskResult? last = null;
            while (session.Status is WorkflowSessionStatus.ReadyToRun or WorkflowSessionStatus.AwaitingReview)
                last = await session.RunCurrentTaskAsync();
            return (contexts, session.Status, last);
        }
        finally
        {
            try { Directory.Delete(workDir, recursive: true); } catch (IOException) { }
        }
    }

    private static TaskNode Node(string id, string output, params string[] upstream) =>
        new(id, "Type" + id,
            upstream.ToDictionary(u => "in_" + u, u => new TaskOutputRef(u, "out")),
            new Dictionary<string, string> { ["out"] = output });

    [Fact]
    public async Task RunCurrentTask_RunTimestamp_UsesTheSessionClock()
    {
        var (contexts, status, _) = await RunAll([Node("a", "report_[[runTimestamp]].json")], _ => SuccessResult());

        status.Should().Be(WorkflowSessionStatus.Completed);
        Path.GetFileName(contexts["a"].OutputPaths["out"]).Should().Be("report_20261217-143005.json");
    }

    [Fact]
    public async Task RunCurrentTask_UpstreamFileName_UsesTheRecordedPath_IncludingAProducedOne()
    {
        // "load" keeps the picked name (reports it); "check" has a fixed name; "assemble" uses both.
        var nodes = new[]
        {
            Node("load", "[[fileNameInclExt]]"),
            Node("check", "check.json", "load"),
            Node("assemble", "[[load.out:fileNameExclExt]]_[[check.out:fileNameInclExt]]_[[runTimestamp]].xlsx", "check"),
        };

        var (contexts, status, _) = await RunAll(nodes, ctx => ctx.TaskId == "load"
            ? SuccessResult() with
            {
                ProducedOutputPaths = new Dictionary<string, string>
                {
                    ["out"] = Path.Combine(ctx.WorkingDirectory, "CLQ response OU-17.xlsx"),
                },
            }
            : SuccessResult());

        status.Should().Be(WorkflowSessionStatus.Completed);
        Path.GetFileName(contexts["assemble"].OutputPaths["out"])
            .Should().Be("CLQ response OU-17_check.json_20261217-143005.xlsx");
        contexts["check"].InputPaths["in_load"].Should().EndWith("CLQ response OU-17.xlsx");
    }

    [Fact]
    public async Task RunCurrentTask_UnfilledTaskFileName_Fails()
    {
        var (_, status, last) = await RunAll([Node("assemble", "[[fileNameInclExt]]")], _ => SuccessResult());

        status.Should().Be(WorkflowSessionStatus.Failed);
        last!.Succeeded.Should().BeFalse();
        last.Messages.Should().Contain(m => m.Severity == MessageSeverity.Error && m.Text.StartsWith(
            "Task 'assemble' does not fill in [[fileNameInclExt]] in output 'out'."));
    }

    [Fact]
    public async Task RunCurrentTask_ResolvedPathTooLong_FailsBeforeTheTaskRuns()
    {
        var longName = new string('n', 200);
        var nodes = new[]
        {
            Node("load", "[[fileNameInclExt]]"),
            Node("assemble", "[[load.out:fileNameExclExt]]_[[load.out:fileNameExclExt]].xlsx", "load"),
        };

        var (contexts, status, last) = await RunAll(nodes, ctx => SuccessResult() with
        {
            ProducedOutputPaths = new Dictionary<string, string>
            {
                ["out"] = Path.Combine(ctx.WorkingDirectory, longName + ".xlsx"),
            },
        });

        status.Should().Be(WorkflowSessionStatus.Failed);
        contexts.Should().NotContainKey("assemble", "the task must not run with a path that cannot be written");
        last!.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().Contain("is longer than 259 characters");
    }

    [Fact]
    public void Constructor_InvalidOutputNamePlaceholder_Throws()
    {
        var def = new WorkflowDefinition("wf", "WF", null, [Node("a", "[[timestamp]].xlsx")]);

        var act = () => new WorkflowSession(
            def, Substitute.For<ITaskRegistry>(), TestWorkDir(), NullLogger<WorkflowSession>.Instance);

        act.Should().Throw<WorkflowDefinitionException>().WithMessage("*unknown placeholder [[timestamp]]*");
    }

    // ── no task replaces the file of another one ───────────────────────────────

    private static TaskResult Picked(TaskExecutionContext ctx, string name) => SuccessResult() with
    {
        ProducedOutputPaths = new Dictionary<string, string> { ["out"] = Path.Combine(ctx.WorkingDirectory, name) },
    };

    [Theory]
    [InlineData("report.json")]
    [InlineData("[[load.out:fileNameInclExt]]")]
    public async Task RunCurrentTask_OutputNameOfAnEarlierTask_FailsBeforeTheTaskRuns(string output)
    {
        var (contexts, status, last) = await RunAll(
            [Node("load", "[[fileNameInclExt]]"), Node("check", output, "load")],
            ctx => Picked(ctx, "Report.json"));

        status.Should().Be(WorkflowSessionStatus.Failed);
        contexts.Should().NotContainKey("check", "it would replace the file of the first task");
        last!.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().Contain("'load'").And.Contain("'check'").And.ContainEquivalentOf("\"report.json\"")
            .And.NotContain("[[fileNameExclExt]]", "only a task that picks its own file can fill that in");
    }

    [Fact]
    public async Task RunCurrentTask_TwoOutputsOfOneTaskGetTheSameName_FailsBeforeTheTaskRuns()
    {
        var node = new TaskNode("a", "Typea", new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["x"] = "[[runTimestamp]].txt", ["y"] = "20261217-143005.txt" });

        var (contexts, status, last) = await RunAll([node], _ => SuccessResult());

        status.Should().Be(WorkflowSessionStatus.Failed);
        contexts.Should().BeEmpty();
        last!.Messages.Single().Text.Should().Contain("\"20261217-143005.txt\"");
    }

    [Fact]
    public async Task RunCurrentTask_ReportedPathOfAnEarlierTask_Fails()
    {
        var (_, status, last) = await RunAll(
            [Node("current", "[[fileNameInclExt]]"), Node("previous", "[[fileNameInclExt]]")],
            ctx => Picked(ctx, ctx.TaskId == "current" ? "Unit A.xlsx" : "unit a.xlsx"));

        status.Should().Be(WorkflowSessionStatus.Failed);
        last!.Messages.Should().ContainSingle(m => m.Severity == MessageSeverity.Error)
            .Which.Text.Should().Contain("'current'").And.Contain("'previous'").And.Contain("\"unit a.xlsx\"");
    }

    [Fact]
    public async Task RunCurrentTask_TellsTheTaskWhichFilesAreTaken()
    {
        var (contexts, status, _) = await RunAll(
            [Node("load", "[[fileNameInclExt]]"), Node("check", "check.json"), Node("last", "last.json")],
            ctx => ctx.TaskId == "load" ? Picked(ctx, "Unit A.xlsx") : SuccessResult());

        status.Should().Be(WorkflowSessionStatus.Completed);
        contexts["load"].TakenOutputPaths.Should().BeEmpty();
        contexts["last"].TakenOutputPaths.Select(t => (Path.GetFileName(t.Key), t.Value))
            .Should().BeEquivalentTo([("Unit A.xlsx", "load"), ("check.json", "check")]);
        contexts["last"].TakenOutputPaths.ContainsKey(Path.Combine(contexts["last"].WorkingDirectory, "UNIT A.XLSX"))
            .Should().BeTrue("Windows file names ignore case");
    }

    // The wrong name is only visible once the upstream file name is filled in.
    [Fact]
    public async Task RunCurrentTask_FilledInNameIsNotAPlainFileName_FailsBeforeTheTaskRuns()
    {
        var (contexts, status, last) = await RunAll(
            [Node("load", "[[fileNameInclExt]]"), Node("check", "[[load.out:fileNameExclExt]]", "load")],
            ctx => Picked(ctx, "Unit A .xlsx"));

        status.Should().Be(WorkflowSessionStatus.Failed);
        contexts.Should().NotContainKey("check");
        last!.Messages.Single().Text.Should().Contain("ends with a trailing '.' or space");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_OutputNameWithAPath_Throws(bool absolute)
    {
        var def = new WorkflowDefinition("wf", "WF", null, [Node("a", absolute ? @"C:\data\original.txt" : @"..\original.txt")]);

        var act = () => new WorkflowSession(
            def, Substitute.For<ITaskRegistry>(), TestWorkDir(), NullLogger<WorkflowSession>.Instance);

        act.Should().Throw<WorkflowDefinitionException>().WithMessage("Task 'a' output 'out': *");
    }

    // A result of the last run is still open in Excel: the user closes it and clicks Run again.
    [Fact]
    public async Task RunCurrentTask_WorkingDirectoryCannotBeEmptied_CanBeRunAgain()
    {
        var workDir = TestWorkDir();
        Directory.CreateDirectory(workDir);
        var open = Path.Combine(workDir, "report.xlsx");
        var task = Substitute.For<IWorkflowTask>();
        task.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>()).Returns(SuccessResult());
        var registry = Substitute.For<ITaskRegistry>();
        registry.FindTask("TypeA").Returns(task);
        var session = new WorkflowSession(
            new WorkflowDefinition("wf", "WF", null, [new TaskNode("a", "TypeA", new Dictionary<string, TaskOutputRef>(), new Dictionary<string, string>())]),
            registry, workDir, NullLogger<WorkflowSession>.Instance);
        try
        {
            await using (new FileStream(open, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                var first = await session.RunCurrentTaskAsync();

                first.Succeeded.Should().BeFalse();
                first.Messages.Should().ContainSingle().Which.Text.Should().Contain("report.xlsx").And.Contain("close it there and run the task again");
                session.Status.Should().Be(WorkflowSessionStatus.ReadyToRun);
                await task.DidNotReceive().ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>());
            }

            (await session.RunCurrentTaskAsync()).Succeeded.Should().BeTrue();
            File.Exists(open).Should().BeFalse("the folder is emptied before the first task runs");
            session.Status.Should().Be(WorkflowSessionStatus.Completed);
        }
        finally { try { Directory.Delete(workDir, recursive: true); } catch (IOException) { } }
    }
}
