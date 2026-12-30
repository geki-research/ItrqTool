using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;

namespace ItrqTool.Infrastructure.Tests;

public sealed class JsonWorkflowLoaderTests
{
    private static string TestWorkDir() =>
        Path.Combine(Path.GetTempPath(), "ItrqTool-infra-tests", Guid.NewGuid().ToString("N"));

    private const string DefaultWorkflowDataRoot = @"C:\ItrqToolTestRoot";

    private static JsonWorkflowLoader Loader(string path, string? workflowDataRoot = null) =>
        new(path, workflowDataRoot ?? DefaultWorkflowDataRoot, NullLogger<JsonWorkflowLoader>.Instance);

    // ── Encoding ───────────────────────────────────────────────────────────────

    [Fact]
    public void LoadAll_NotUtf8_IsAFailureWithTheReason_AndTheOtherFilesLoad()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            const string json = """{ "hierarchicalPath": "@", "name": "Prüfung", "tasks": [] }""";
            File.WriteAllText(Path.Combine(dir, "bad.json"), json.Replace("@", "A:Büro"), System.Text.Encoding.Latin1);
            File.WriteAllText(Path.Combine(dir, "good.json"), json.Replace("@", "C"));
            // Its working folder contains the refused workflow's, whose results it would delete.
            File.WriteAllText(Path.Combine(dir, "outer.json"), """{ "hierarchicalPath": "A", "name": "Büro", "tasks": [] }""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().ContainSingle().Which.Name.Should().Be("Prüfung");
            result.Failures.Should().HaveCount(2);
            result.Failures.Single(f => f.FilePath.EndsWith("bad.json")).ErrorMessage.Should()
                .EndWith("bad.json' is not saved as UTF-8. Save it as UTF-8 and try again.");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Constructor validation ─────────────────────────────────────────────────

    [Fact]
    public void Constructor_NullPath_Throws()
    {
        var act = () => new JsonWorkflowLoader(null!, DefaultWorkflowDataRoot, NullLogger<JsonWorkflowLoader>.Instance);
        act.Should().Throw<ArgumentNullException>()
            .WithParameterName("workflowsDirectoryPath");
    }

    [Fact]
    public void Constructor_WhitespacePath_Throws()
    {
        var act = () => new JsonWorkflowLoader("   ", DefaultWorkflowDataRoot, NullLogger<JsonWorkflowLoader>.Instance);
        act.Should().Throw<ArgumentException>()
            .WithParameterName("workflowsDirectoryPath");
    }

    [Fact]
    public void Constructor_NullWorkflowDataRoot_Throws()
    {
        var act = () => new JsonWorkflowLoader(TestWorkDir(), null!, NullLogger<JsonWorkflowLoader>.Instance);
        act.Should().Throw<ArgumentNullException>()
            .WithParameterName("workflowDataRoot");
    }

    [Fact]
    public void Constructor_WhitespaceWorkflowDataRoot_Throws()
    {
        var act = () => new JsonWorkflowLoader(TestWorkDir(), "   ", NullLogger<JsonWorkflowLoader>.Instance);
        act.Should().Throw<ArgumentException>()
            .WithParameterName("workflowDataRoot");
    }

    // ── Directory existence ────────────────────────────────────────────────────

    [Fact]
    public void LoadAll_DirectoryDoesNotExist_ThrowsDirectoryNotFoundException()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "nope");
        var act = () => Loader(missing).LoadAll();
        act.Should().Throw<DirectoryNotFoundException>();
    }

    [Fact]
    public void LoadAll_EmptyDirectory_ReturnsEmptyResult()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var result = Loader(dir).LoadAll();
            result.Workflows.Should().BeEmpty();
            result.Failures.Should().BeEmpty();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Happy paths ────────────────────────────────────────────────────────────

    [Fact]
    public void LoadAll_SingleValidFileWithEmptyTaskList_LoadsSuccessfully()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "wf.json"),
                """{"hierarchicalPath": "wf1", "name": "WF One", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().HaveCount(1);
            result.Workflows[0].HierarchicalPath.Should().Be("wf1");
            result.Workflows[0].Name.Should().Be("WF One");
            result.Workflows[0].Nodes.Should().BeEmpty();
            result.Failures.Should().BeEmpty();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_SingleValidFileWithTasks_LoadsSuccessfully()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "smoketest.json"), """
                {
                    "hierarchicalPath": "smoketest",
                    "name": "Smoke Test",
                    "tasks": [
                        {
                            "id": "first",
                            "type": "NoOp",
                            "inputs": {},
                            "outputs": { "out": "first_output.txt" }
                        },
                        {
                            "id": "second",
                            "type": "NoOp",
                            "inputs": { "in": "first.out" },
                            "outputs": { "out": "second_output.txt" }
                        }
                    ]
                }
                """);

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows.Should().HaveCount(1);
            var wf = result.Workflows[0];
            wf.HierarchicalPath.Should().Be("smoketest");
            wf.Nodes.Should().HaveCount(2);
            wf.Nodes[0].Id.Should().Be("first");
            wf.Nodes[0].Inputs.Should().BeEmpty();
            wf.Nodes[1].Id.Should().Be("second");
            wf.Nodes[1].Inputs["in"].Should().Be(new TaskOutputRef("first", "out"));
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Failure paths ──────────────────────────────────────────────────────────

    [Fact]
    public void LoadAll_MalformedJson_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "bad.json");
            File.WriteAllText(file, "{ not valid json");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].FilePath.Should().Be(file);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_MissingRequiredField_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Missing top-level "hierarchicalPath"
            var file = Path.Combine(dir, "missing.json");
            File.WriteAllText(file, """{"name": "NoId", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].FilePath.Should().Be(file);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_WorkflowWithCycle_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "cycle.json");
            File.WriteAllText(file, """
                {
                    "hierarchicalPath": "cyclic",
                    "name": "Cyclic",
                    "tasks": [
                        {"id": "a", "type": "T", "inputs": {"in": "b.out"}, "outputs": {"out": "a.txt"}},
                        {"id": "b", "type": "T", "inputs": {"in": "a.out"}, "outputs": {"out": "b.txt"}}
                    ]
                }
                """);

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].FilePath.Should().Be(file);
            result.Failures[0].ErrorMessage.Should().Contain("cycle");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_WorkflowWithMissingReference_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "missing-ref.json");
            File.WriteAllText(file, """
                {
                    "hierarchicalPath": "missing-ref",
                    "name": "Missing Ref",
                    "tasks": [
                        {"id": "a", "type": "T", "inputs": {"in": "ghost.out"}, "outputs": {}}
                    ]
                }
                """);

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].FilePath.Should().Be(file);
            result.Failures[0].ErrorMessage.Should().Contain("unknown upstream task");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_MalformedInputReference_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // "nodot" has no '.' separator
            var file = Path.Combine(dir, "malformed-ref.json");
            File.WriteAllText(file, """
                {
                    "hierarchicalPath": "malformed",
                    "name": "Malformed",
                    "tasks": [
                        {"id": "a", "type": "T", "inputs": {"in": "nodot"}, "outputs": {}}
                    ]
                }
                """);

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].FilePath.Should().Be(file);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Mixed results ──────────────────────────────────────────────────────────

    [Fact]
    public void LoadAll_MixOfValidAndInvalid_PopulatesBothLists()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var validFile = Path.Combine(dir, "a_valid.json");
            var badFile = Path.Combine(dir, "b_malformed.json");
            var cycleFile = Path.Combine(dir, "c_cycle.json");

            File.WriteAllText(validFile, """{"hierarchicalPath": "valid", "name": "Valid", "tasks": []}""");
            File.WriteAllText(badFile, "{ not valid json");
            File.WriteAllText(cycleFile, """
                {
                    "hierarchicalPath": "cyclic",
                    "name": "Cyclic",
                    "tasks": [
                        {"id": "a", "type": "T", "inputs": {"in": "b.out"}, "outputs": {"out": "a.txt"}},
                        {"id": "b", "type": "T", "inputs": {"in": "a.out"}, "outputs": {"out": "b.txt"}}
                    ]
                }
                """);

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().HaveCount(1);
            result.Workflows[0].HierarchicalPath.Should().Be("valid");
            result.Failures.Should().HaveCount(2);
            result.Failures.Select(f => f.FilePath)
                .Should().Contain(badFile)
                .And.Contain(cycleFile);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── File filtering ─────────────────────────────────────────────────────────

    [Fact]
    public void LoadAll_NonJsonFiles_AreIgnored()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "workflow.json"),
                """{"hierarchicalPath": "wf1", "name": "WF1", "tasks": []}""");
            File.WriteAllText(Path.Combine(dir, "readme.txt"), "this is not JSON");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().HaveCount(1);
            result.Failures.Should().BeEmpty();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_SubdirectoryFiles_AreIgnored()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "root.json"),
                """{"hierarchicalPath": "root-wf", "name": "Root", "tasks": []}""");

            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            File.WriteAllText(Path.Combine(sub, "sub.json"),
                """{"hierarchicalPath": "sub-wf", "name": "Sub", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().HaveCount(1);
            result.Workflows[0].HierarchicalPath.Should().Be("root-wf");
            result.Failures.Should().BeEmpty();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Ordering ───────────────────────────────────────────────────────────────

    [Fact]
    public void LoadAll_ResultsOrderedByFileName()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // Created in non-alphabetical order; result must be sorted by filename.
            File.WriteAllText(Path.Combine(dir, "c.json"), """{"hierarchicalPath": "cid", "name": "C", "tasks": []}""");
            File.WriteAllText(Path.Combine(dir, "a.json"), """{"hierarchicalPath": "aid", "name": "A", "tasks": []}""");
            File.WriteAllText(Path.Combine(dir, "b.json"), """{"hierarchicalPath": "bid", "name": "B", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().HaveCount(3);
            result.Workflows[0].HierarchicalPath.Should().Be("aid");
            result.Workflows[1].HierarchicalPath.Should().Be("bid");
            result.Workflows[2].HierarchicalPath.Should().Be("cid");
            result.Failures.Should().BeEmpty();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Parameters deserialization ─────────────────────────────────────────────

    [Fact]
    public void LoadAll_NodeWithParameters_DeserializesCorrectly()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "params.json"), """
                {
                    "hierarchicalPath": "wf1",
                    "name": "WF One",
                    "tasks": [
                        {
                            "id": "t1",
                            "type": "NoOp",
                            "inputs": {},
                            "outputs": {},
                            "parameters": { "foo": "bar" }
                        }
                    ]
                }
                """);

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Nodes[0].Parameters["foo"].Should().Be("bar");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Group field deserialization ────────────────────────────────────────────

    [Fact]
    public void LoadAll_GroupFieldPresent_DeserializesCorrectly()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "grouped.json"),
                """{"hierarchicalPath": "wf1", "name": "WF One", "group": "2025 Audit", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().Be("2025 Audit");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_GroupFieldAbsent_GroupIsNull()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "nogroup.json"),
                """{"hierarchicalPath": "wf1", "name": "WF One", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().BeNull();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_GroupFieldExplicitNull_GroupIsNull()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "nullgroup.json"),
                """{"hierarchicalPath": "wf1", "name": "WF One", "group": null, "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().BeNull();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_NodeWithoutParameters_DefaultsToEmptyNotNull()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "noparams.json"), """
                {
                    "hierarchicalPath": "wf1",
                    "name": "WF One",
                    "tasks": [
                        {
                            "id": "t1",
                            "type": "NoOp",
                            "inputs": {},
                            "outputs": {}
                        }
                    ]
                }
                """);

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Nodes[0].Parameters.Should().NotBeNull().And.BeEmpty();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Hierarchical id — validation ───────────────────────────────────────────

    [Theory]
    [InlineData("A::B", "a_empty.json")]
    [InlineData(":B",   "b_leading.json")]
    [InlineData("A:",   "c_trailing.json")]
    public void LoadAll_IdWithEmptySegment_ReturnsAsFailure(string id, string file)
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, file),
                $$"""{ "hierarchicalPath": "{{id}}", "name": "WF", "tasks": [] }""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("empty segment");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("A/B:C")]
    [InlineData("A:B/C")]
    public void LoadAll_IdSegmentContainsForwardSlash_ReturnsAsFailure(string id)
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "slash.json"),
                $$"""{ "hierarchicalPath": "{{id}}", "name": "WF", "tasks": [] }""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("illegal");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_HierarchicalId_LoadsSuccessfully()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "hier.json"),
                """{"hierarchicalPath": "A:B:task", "name": "Hierarchical", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows.Should().HaveCount(1);
            result.Workflows[0].HierarchicalPath.Should().Be("A:B:task");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Hierarchical id — group derivation ────────────────────────────────────

    [Fact]
    public void LoadAll_HierarchicalId_NoGroup_DeriveGroupAsFullId()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "derive.json"),
                """{"hierarchicalPath": "A:B:task", "name": "WF", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().Be("A:B:task");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_TwoSegmentId_NoGroup_DeriveGroupAsFullId()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "two.json"),
                """{"hierarchicalPath": "Audit:task", "name": "WF", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().Be("Audit:task");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_HierarchicalIdWithSpaces_NoGroup_DeriveGroupAsFullId()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "spaces.json"),
                """{"hierarchicalPath": "RefYear2025:Phase 0", "name": "WF", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().Be("RefYear2025:Phase 0");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_HierarchicalId_ExplicitGroupNotOverridden()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "explicit.json"),
                """{"hierarchicalPath": "A:B:task", "name": "WF", "group": "Custom", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().Be("Custom");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_FlatId_NoGroup_GroupRemainsNull()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "flat.json"),
                """{"hierarchicalPath": "simple", "name": "WF", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows[0].Group.Should().BeNull();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Name field — validation (BL-060) ───────────────────────────────────────

    [Fact]
    public void LoadAll_MissingName_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "noname.json");
            File.WriteAllText(file, """{"hierarchicalPath": "wf1", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].FilePath.Should().Be(file);
            result.Failures[0].ErrorMessage.Should().Contain("name");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Duplicate identity — validation (BL-060) ───────────────────────────────

    [Fact]
    public void LoadAll_DuplicateHierarchicalPathAndName_SecondFileReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "a_first.json"),
                """{"hierarchicalPath": "shared:path", "name": "Same Name", "tasks": []}""");
            var secondFile = Path.Combine(dir, "b_second.json");
            File.WriteAllText(secondFile,
                """{"hierarchicalPath": "shared:path", "name": "Same Name", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().HaveCount(1);
            result.Failures.Should().HaveCount(1);
            result.Failures[0].FilePath.Should().Be(secondFile);
            result.Failures[0].ErrorMessage.Should().Contain("Duplicate workflow identity");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Working folders: one per workflow, none inside another ─────────────────

    /// <summary>Writes one file per (file name, hierarchicalPath, name) and loads the folder.</summary>
    private static WorkflowLoadResult LoadFolder(params (string File, string Path, string Name)[] workflows)
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var (file, path, name) in workflows)
                File.WriteAllText(Path.Combine(dir, file),
                    $$"""{"hierarchicalPath": "{{path}}", "name": "{{name}}", "tasks": []}""");
            return Loader(dir).LoadAll();
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_IdentitiesThatDifferOnlyInCase_SecondFileFailsNamingTheFirst()
    {
        var result = LoadFolder(
            ("a.json", "Audit:Stage 0", "RLQ Validation"),
            ("b.json", "Audit:stage 0", "RLQ validation"));

        result.Workflows.Should().ContainSingle().Which.HierarchicalPath.Should().Be("Audit:Stage 0");
        var failure = result.Failures.Should().ContainSingle().Subject;
        Path.GetFileName(failure.FilePath).Should().Be("b.json");
        failure.ErrorMessage.Should().Contain("Duplicate workflow identity").And.Contain("a.json");
    }

    // Running the outer workflow would delete the results of the ones inside, so only the outer one is refused.
    [Theory]
    [InlineData("a-outer.json")]
    [InlineData("z-outer.json")]
    public void LoadAll_WorkflowFolderContainsOthers_OnlyTheOuterOneFails(string outerFile)
    {
        var result = LoadFolder(
            (outerFile, "ITRQ", "Stage 0"),
            ("b.json", "ITRQ:Stage 0", "RLQ Validation"),
            ("c.json", "ITRQ:stage 0:Part 1", "CLQ Validation"),
            ("d.json", "ITRQ", "Stage 1"));

        result.Workflows.Select(w => w.Name).Should().BeEquivalentTo("RLQ Validation", "CLQ Validation", "Stage 1");
        var failure = result.Failures.Should().ContainSingle().Subject;
        Path.GetFileName(failure.FilePath).Should().Be(outerFile);
        failure.ErrorMessage.Should().Contain("b.json").And.Contain("c.json").And.NotContain("d.json");
    }

    [Fact]
    public void LoadAll_ThreeLevels_EveryFolderThatContainsAnotherFails()
    {
        var result = LoadFolder(("a.json", "A", "B"), ("b.json", "A:B", "C"), ("c.json", "A:B:C", "D"));

        result.Workflows.Should().ContainSingle().Which.Name.Should().Be("D");
        result.Failures.Select(f => Path.GetFileName(f.FilePath)).Should().BeEquivalentTo("a.json", "b.json");
    }

    [Theory]
    [InlineData("""[{"id": "a", "type": "T", "inputs": {"in": "ghost.out"}, "outputs": {}}]""")]
    [InlineData("""[{"id": "a", "type": "T", "inputs": {"in": "nodot"}, "outputs": {}}]""")]
    [InlineData("""[{"id": "a", "inputs": {}, "outputs": {}}]""")]
    [InlineData("""[{"id": "a", "type": "T", "inputs": {}, "outputs": {}, "parameters": {"rank": 1}}]""")]
    public void LoadAll_InnerWorkflowHasAnErrorOfItsOwn_OuterOneStillFails(string tasks)
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "outer.json"),
                """{"hierarchicalPath": "ITRQ", "name": "Stage 0", "tasks": []}""");
            File.WriteAllText(Path.Combine(dir, "inner.json"),
                $$"""{"hierarchicalPath": "ITRQ:Stage 0", "name": "RLQ", "tasks": {{tasks}}}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(2);
            result.Failures.Single(f => f.FilePath.EndsWith("outer.json")).ErrorMessage
                .Should().Contain("inner.json", "its results may still be there from an earlier run");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_SimilarFolderNames_AreNotNested()
    {
        var result = LoadFolder(
            ("a.json", "ITRQ", "Stage 1"),
            ("b.json", "ITRQ:Stage 10", "RLQ"),
            ("c.json", "ITRQ:Stage 1 old", "RLQ"));

        result.Failures.Should().BeEmpty();
        result.Workflows.Should().HaveCount(3);
    }

    // ── Filesystem hardening — segment legality (BL-061) ───────────────────────

    [Fact]
    public void LoadAll_IdSegmentContainsAsterisk_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "star.json"),
                """{"hierarchicalPath": "A:B*C", "name": "WF", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("illegal");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_NameContainsIllegalChar_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "namestar.json"),
                """{"hierarchicalPath": "wf1", "name": "Bad*Name", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("illegal");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_NameContainsControlChar_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // The "\\u0001" below is a literal JSON string escape (6 source chars,
            // one backslash), decoded by the JSON parser into an actual U+0001
            // character in the deserialized name string.
            File.WriteAllText(Path.Combine(dir, "control.json"),
                "{\"hierarchicalPath\": \"wf1\", \"name\": \"Bad\\u0001Name\", \"tasks\": []}");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("control character");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_NameEndsWithTrailingDot_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "trailingdot.json"),
                """{"hierarchicalPath": "wf1", "name": "Trailing Dot.", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("trailing");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_NameEndsWithTrailingSpace_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "trailingspace.json"),
                """{"hierarchicalPath": "wf1", "name": "Trailing Space ", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("trailing");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_HierarchicalPathIsBareReservedDeviceName_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // File name is deliberately NOT "nul.json": Windows redirects writes to
            // a file whose base name is a reserved device name to the device itself,
            // so such a file is never actually created for the loader to find.
            File.WriteAllText(Path.Combine(dir, "bare-reserved-name.json"),
                """{"hierarchicalPath": "NUL", "name": "WF", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("reserved device name");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_HierarchicalPathIsReservedDeviceNameWithExtension_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "contxt.json"),
                """{"hierarchicalPath": "con.txt", "name": "WF", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("reserved device name");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_NormalWorkflow_StillLoadsUnderHardenedValidator()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "normal.json"),
                """{"hierarchicalPath": "ITRQ RefYear2025:Stage 0", "name": "Normal Workflow", "tasks": []}""");

            var result = Loader(dir).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows.Should().HaveCount(1);
            result.Workflows[0].Name.Should().Be("Normal Workflow");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── Filesystem hardening — resolved working-directory path length (BL-061) ─

    [Fact]
    public void LoadAll_ResolvedPathJustOverLimit_ReturnsAsFailure()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // root(100) + '\' + path(50) + '\' + name(47) -> workingDirPathLength = 200
            // 200 + ChildBudget(60) = 260 > MaxPath(259) -> rejected
            var root = new string('R', 100);
            var hierarchicalPath = new string('A', 50);
            var name = new string('B', 47);
            File.WriteAllText(Path.Combine(dir, "toolong.json"),
                $$"""{"hierarchicalPath": "{{hierarchicalPath}}", "name": "{{name}}", "tasks": []}""");

            var result = Loader(dir, root).LoadAll();

            result.Workflows.Should().BeEmpty();
            result.Failures.Should().HaveCount(1);
            result.Failures[0].ErrorMessage.Should().Contain("too long");
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    [Fact]
    public void LoadAll_ResolvedPathJustUnderLimit_LoadsSuccessfully()
    {
        var dir = TestWorkDir();
        Directory.CreateDirectory(dir);
        try
        {
            // root(100) + '\' + path(50) + '\' + name(46) -> workingDirPathLength = 199
            // 199 + ChildBudget(60) = 259 == MaxPath(259) -> not over, loads
            var root = new string('R', 100);
            var hierarchicalPath = new string('A', 50);
            var name = new string('B', 46);
            File.WriteAllText(Path.Combine(dir, "justunder.json"),
                $$"""{"hierarchicalPath": "{{hierarchicalPath}}", "name": "{{name}}", "tasks": []}""");

            var result = Loader(dir, root).LoadAll();

            result.Failures.Should().BeEmpty();
            result.Workflows.Should().HaveCount(1);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }

    // ── mistakes that would otherwise change the workflow without a word ──────

    private static string? CheckTasks(string tasks, string more = "") =>
        Loader(@"C:\none").Check($$"""{ "hierarchicalPath": "G", "name": "W"{{more}}, "tasks": [ {{tasks}} ] }""", "wf.json");

    private static string Task(string more = "", string inputs = "{}", string outputs = "{}") =>
        $$"""{ "id": "a", "type": "T", "inputs": {{inputs}}, "outputs": {{outputs}}{{more}} }""";

    [Theory]
    [InlineData(""", "paramters": { "rank": "2" }""", "'paramters'")]
    [InlineData(""", "Parameter": { "rank": "2" }""", "'Parameter'")]
    [InlineData(""", "comment": "x", "note": null""", "'comment', 'note'")]
    public void Check_UnknownTaskField_NamesTaskAndField(string more, string fields) =>
        CheckTasks(Task(more)).Should().StartWith("Task 'a' has ").And.Contain($"doesn't know: {fields}. Known are: ");

    [Fact]
    public void Check_UnknownWorkflowField_NamesTheField() =>
        CheckTasks(Task(), """, "descripton": "x" """).Should().StartWith("The workflow has a field that ItrqTool doesn't know: 'descripton'.");

    [Fact]
    public void Check_KnownFieldsInAnyCase_AreAccepted() =>
        CheckTasks("""{ "ID": "a", "Type": "T", "INPUTS": {}, "outputs": {}, "Parameters": { "x": null } }""", """, "Group": "g" """)
            .Should().BeNull();

    [Theory]
    [InlineData("in", """{ "in": null }""", "{}", "Task 'a' input 'in' is null: expected 'taskId.outputKey'.")]
    [InlineData("out", "{}", """{ "out": null }""", "Task 'a' output 'out' is null: expected a file name.")]
    public void Check_NullEntry_NamesTaskAndEntry(string _, string inputs, string outputs, string message) =>
        CheckTasks(Task(inputs: inputs, outputs: outputs)).Should().Be(message);

    [Fact]
    public void Check_NullTask_IsNamedByItsPosition() =>
        CheckTasks(Task() + ", null").Should().Be("Task number 2 in 'tasks' is null.");

    [Fact]
    public void Check_TaskWithoutId_IsNamedByItsPosition() =>
        CheckTasks(Task() + """, { "type": "T" }""").Should().Be("Task 'id' is required (task number 2).");

    [Fact]
    public void Check_TwoTasksWithOneId_NamesTheId() =>
        CheckTasks(Task() + ", " + Task()).Should().Be("2 tasks have the id 'a'. Give each task its own id.");

    [Fact]
    public void Check_ParametersThatDifferOnlyInCase_NamesBoth() =>
        CheckTasks(Task(""", "parameters": { "rank": "1", "Rank": "2" }""")).Should()
            .StartWith("Task 'a' has the parameters 'rank' and 'Rank', which count as the same one");

    [Fact]
    public void LoadAll_ShippedWorkflows_AllLoad()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!root!.EnumerateFiles("*.slnx").Any()) root = root.Parent;
        var folder = Path.Combine(root.FullName, "workflows");

        var result = Loader(folder).LoadAll();

        result.Failures.Should().BeEmpty();
        result.Workflows.Should().HaveCount(Directory.GetFiles(folder, "*.json").Length);
    }
}
