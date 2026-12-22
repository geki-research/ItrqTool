using FluentAssertions;
using Xunit;
using ItrqTool.Domain;

namespace ItrqTool.Domain.Tests;

public sealed class WorkflowGraphTests
{
    [Fact]
    public void SingleNode_ReturnsOneElement()
    {
        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "a.csv" });
        var def = new WorkflowDefinition("wf", "WF", null, [node]);

        var order = new WorkflowGraph(def).GetTopologicalOrder();

        order.Should().ContainSingle().Which.Id.Should().Be("a");
    }

    [Fact]
    public void LinearChain_ReturnsCorrectTopologicalOrder()
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "a.csv" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("a", "out") },
            new Dictionary<string, string> { ["out"] = "b.csv" });
        var c = new TaskNode("c", "TypeC",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("b", "out") },
            new Dictionary<string, string> { ["out"] = "c.csv" });
        var def = new WorkflowDefinition("wf", "WF", null, [a, b, c]);

        var order = new WorkflowGraph(def).GetTopologicalOrder();

        order.Select(n => n.Id).Should().Equal("a", "b", "c");
    }

    [Fact]
    public void Cycle_ThrowsWorkflowDefinitionException()
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("b", "out") },
            new Dictionary<string, string> { ["out"] = "a.csv" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("a", "out") },
            new Dictionary<string, string> { ["out"] = "b.csv" });
        var def = new WorkflowDefinition("wf", "WF", null, [a, b]);

        var act = () => new WorkflowGraph(def);

        act.Should().ThrowExactly<WorkflowDefinitionException>();
    }

    [Fact]
    public void MissingUpstreamTaskId_ThrowsWorkflowDefinitionException()
    {
        var node = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("ghost", "out") },
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [node]);

        var act = () => new WorkflowGraph(def);

        act.Should().ThrowExactly<WorkflowDefinitionException>()
            .WithMessage("*unknown upstream task*");
    }

    [Fact]
    public void MissingUpstreamOutputKey_ThrowsWorkflowDefinitionException()
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "a.csv" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("a", "missing") },
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [a, b]);

        var act = () => new WorkflowGraph(def);

        act.Should().ThrowExactly<WorkflowDefinitionException>()
            .WithMessage("*unknown output key*");
    }

    [Fact]
    public void DisconnectedMultiRootGraph_ReturnsAllNodes()
    {
        var a = new TaskNode("a", "TypeA",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "a.csv" });
        var b = new TaskNode("b", "TypeB",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("a", "out") },
            new Dictionary<string, string>());
        var c = new TaskNode("c", "TypeC",
            new Dictionary<string, TaskOutputRef>(),
            new Dictionary<string, string> { ["out"] = "c.csv" });
        var d = new TaskNode("d", "TypeD",
            new Dictionary<string, TaskOutputRef> { ["in"] = new TaskOutputRef("c", "out") },
            new Dictionary<string, string>());
        var def = new WorkflowDefinition("wf", "WF", null, [a, b, c, d]);

        var ids = new WorkflowGraph(def).GetTopologicalOrder().Select(n => n.Id).ToList();

        ids.Should().HaveCount(4).And.Contain(["a", "b", "c", "d"]);
        ids.IndexOf("a").Should().BeLessThan(ids.IndexOf("b"));
        ids.IndexOf("c").Should().BeLessThan(ids.IndexOf("d"));
    }

    // ── file order decides between ready tasks ─────────────────────────────────

    private static IEnumerable<string> OrderOf(params TaskNode[] nodes) =>
        new WorkflowGraph(new WorkflowDefinition("wf", "WF", null, nodes)).GetTopologicalOrder().Select(n => n.Id);

    [Fact]
    public void FileOrderRespectingInputs_IsKeptExactly()
    {
        // load-b has no inputs, but is listed after process-a and must not be moved ahead of it.
        OrderOf(
            Node("load-a", "a.csv"),
            Node("process-a", "pa.csv", ("in", "load-a")),
            Node("load-b", "b.csv"),
            Node("process-b", "pb.csv", ("in", "load-b"), ("other", "process-a")),
            Node("load-c", "c.csv"))
            .Should().Equal("load-a", "process-a", "load-b", "process-b", "load-c");
    }

    [Fact]
    public void TaskListedBeforeItsUpstream_RunsRightAfterIt_AheadOfLaterTasks()
    {
        OrderOf(
            Node("process-a", "pa.csv", ("in", "load-a")),
            Node("load-a", "a.csv"),
            Node("load-b", "b.csv"))
            .Should().Equal("load-a", "process-a", "load-b");
    }

    // ── output-name placeholders ───────────────────────────────────────────────

    private static TaskNode Node(string id, string output, params (string Key, string TaskId)[] inputs) =>
        new(id, "Type" + id,
            inputs.ToDictionary(i => i.Key, i => new TaskOutputRef(i.TaskId, "out")),
            new Dictionary<string, string> { ["out"] = output });

    [Fact]
    public void OutputNamePlaceholder_ReferenceToAncestorTwoLevelsUp_IsAccepted()
    {
        var def = new WorkflowDefinition("wf", "WF", null,
        [
            Node("load", "[[fileNameInclExt]]"),
            Node("validate", "report.json", ("in", "load")),
            Node("assemble", "[[load.out:fileNameExclExt]]_[[runTimestamp]].xlsx", ("in", "validate")),
        ]);

        var act = () => new WorkflowGraph(def);

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("[[sibling.out:fileNameInclExt]]", "which is not upstream of 'b'")]
    [InlineData("[[c.out:fileNameInclExt]]", "which is not upstream of 'b'")]
    [InlineData("[[b.out:fileNameInclExt]]", "which is not upstream of 'b'")]
    [InlineData("[[ghost.out:fileNameInclExt]]", "refers to unknown task 'ghost'")]
    [InlineData("[[a.missing:fileNameInclExt]]", "refers to unknown output key 'missing' on task 'a'")]
    [InlineData("[[timestamp]].xlsx", "unknown placeholder [[timestamp]]")]
    public void OutputNamePlaceholder_Invalid_ThrowsNamingTaskAndOutput(string output, string expected)
    {
        // a → b → c; "sibling" runs independently of b.
        var def = new WorkflowDefinition("wf", "WF", null,
        [
            Node("a", "a.csv"),
            Node("sibling", "s.csv"),
            Node("b", output, ("in", "a")),
            Node("c", "c.csv", ("in", "b")),
        ]);

        var act = () => new WorkflowGraph(def);

        act.Should().ThrowExactly<WorkflowDefinitionException>()
            .Which.Message.Should().StartWith("Task 'b' output 'out': ").And.Contain(expected);
    }
}
