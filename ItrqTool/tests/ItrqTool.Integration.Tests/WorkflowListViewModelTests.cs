using System.IO;
using FluentAssertions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Presentation.UIModels;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Integration.Tests;

public sealed class WorkflowListViewModelTests
{
    private static WorkflowListViewModel MakeVm(IWorkflowLoader loader) => new(loader);

    private static IWorkflowLoader LoaderWith(
        IReadOnlyList<WorkflowDefinition> workflows,
        IReadOnlyList<WorkflowLoadFailure> failures)
    {
        var loader = Substitute.For<IWorkflowLoader>();
        loader.LoadAll().Returns(new WorkflowLoadResult(workflows, failures));
        return loader;
    }

    [Fact]
    public void Load_WhenNoFailures_HasFailuresIsFalse()
    {
        var workflow = new WorkflowDefinition("wf1", "Workflow 1", null, []);
        var loader = LoaderWith([workflow], []);
        var vm = MakeVm(loader);

        vm.Load();

        vm.HasFailures.Should().BeFalse();
        vm.Failures.Should().BeEmpty();
        vm.FailureSummary.Should().BeEmpty();
    }

    [Fact]
    public void Load_WhenOneFailure_PopulatesBannerSingular()
    {
        var failure = new WorkflowLoadFailure(@"C:\some\path\bad.json", "Unexpected token");
        var loader = LoaderWith([], [failure]);
        var vm = MakeVm(loader);

        vm.Load();

        vm.HasFailures.Should().BeTrue();
        vm.Failures.Should().HaveCount(1);
        vm.Failures[0].FileName.Should().Be("bad.json");
        vm.Failures[0].ErrorMessage.Should().Be("Unexpected token");
        vm.FailureSummary.Should().Be("1 workflow file failed to load.");
        vm.ShowFailureDetails.Should().BeFalse();
    }

    [Fact]
    public void Load_WhenMultipleFailures_PopulatesBannerPlural()
    {
        var failures = new[]
        {
            new WorkflowLoadFailure(@"C:\path\one.json", "Syntax error"),
            new WorkflowLoadFailure(@"C:\path\two.json", "Missing field")
        };
        var loader = LoaderWith([], failures);
        var vm = MakeVm(loader);

        vm.Load();

        vm.FailureSummary.Should().Be("2 workflow files failed to load.");
    }

    [Fact]
    public void ToggleFailureDetails_FlipsVisibility()
    {
        var failure = new WorkflowLoadFailure(@"C:\some\path\bad.json", "Unexpected token");
        var loader = LoaderWith([], [failure]);
        var vm = MakeVm(loader);
        vm.Load();

        vm.ShowFailureDetails.Should().BeFalse();

        vm.ToggleFailureDetailsCommand.Execute(null);
        vm.ShowFailureDetails.Should().BeTrue();

        vm.ToggleFailureDetailsCommand.Execute(null);
        vm.ShowFailureDetails.Should().BeFalse();
    }

    // ── Grouping ───────────────────────────────────────────────────────────────

    [Fact]
    public void Load_TwoWorkflowsInSameGroup_ProduceOneGroupWithTwoLeaves()
    {
        var wf1 = new WorkflowDefinition("wf1", "Alpha", "Audit 2025", []);
        var wf2 = new WorkflowDefinition("wf2", "Beta", "Audit 2025", []);
        var loader = LoaderWith([wf1, wf2], []);
        var vm = MakeVm(loader);

        vm.Load();

        vm.WorkflowGroups.Should().HaveCount(1);
        vm.WorkflowGroups[0].GroupName.Should().Be("Audit 2025");
        vm.WorkflowGroups[0].Children.OfType<WorkflowListItem>().Should().HaveCount(2);
    }

    [Fact]
    public void Load_OneGroupedOneUngrouped_UngroupedIsLast()
    {
        var wf1 = new WorkflowDefinition("wf1", "Named Workflow", "Audit", []);
        var wf2 = new WorkflowDefinition("wf2", "Bare Workflow", null, []);
        var loader = LoaderWith([wf1, wf2], []);
        var vm = MakeVm(loader);

        vm.Load();

        vm.WorkflowGroups.Should().HaveCount(2);
        vm.WorkflowGroups[0].GroupName.Should().Be("Audit");
        vm.WorkflowGroups[1].GroupName.Should().Be("Ungrouped");
    }

    [Fact]
    public void Load_NullGroup_AppearsUnderUngrouped()
    {
        var wf = new WorkflowDefinition("wf1", "Some Workflow", null, []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        vm.WorkflowGroups.Should().HaveCount(1);
        vm.WorkflowGroups[0].GroupName.Should().Be("Ungrouped");
        vm.WorkflowGroups[0].Children.OfType<WorkflowListItem>().Should().HaveCount(1);
    }

    [Fact]
    public void Load_SelectedWorkflowIsNull_AfterLoad()
    {
        var wf = new WorkflowDefinition("wf1", "Workflow 1", "Group A", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        vm.SelectedWorkflow.Should().BeNull();
    }

    [Fact]
    public void SelectCurrentCommand_CanExecuteIsFalse_WhenNoSelection()
    {
        var wf = new WorkflowDefinition("wf1", "Workflow 1", "Group A", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);
        vm.Load();

        vm.SelectCurrentCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void SelectCurrentCommand_CanExecuteIsTrue_WhenWorkflowSelected()
    {
        var wf = new WorkflowDefinition("wf1", "Workflow 1", "Group A", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);
        vm.Load();
        vm.SelectedWorkflow = vm.WorkflowGroups[0].Children.OfType<WorkflowListItem>().First();

        vm.SelectCurrentCommand.CanExecute(null).Should().BeTrue();
    }

    [Fact]
    public void SelectCurrentCommand_OpensTheExplicitArgument_NotTheLastOrStaleField()
    {
        var wf1 = new WorkflowDefinition("wf1", "Workflow 1", "G", []);
        var wf2 = new WorkflowDefinition("wf2", "Workflow 2", "G", []);
        var wf3 = new WorkflowDefinition("wf3", "Workflow 3", "G", []);
        var loader = LoaderWith([wf1, wf2, wf3], []);
        var vm = MakeVm(loader);
        vm.Load();
        var leaves = vm.WorkflowGroups[0].Children.OfType<WorkflowListItem>().ToList();
        var firstLeaf = leaves.Single(l => l.IdentityKey == wf1.IdentityKey);
        var thirdLeaf = leaves.Single(l => l.IdentityKey == wf3.IdentityKey);

        WorkflowDefinition? selected = null;
        vm.WorkflowSelected += def => selected = def;

        vm.SelectCurrentCommand.Execute(firstLeaf);
        selected!.HierarchicalPath.Should().Be("wf1");

        vm.SelectCurrentCommand.Execute(thirdLeaf);
        selected!.HierarchicalPath.Should().Be("wf3");
    }

    [Fact]
    public void SelectCurrentCommand_SameHierarchicalPathDifferentName_OpensDistinctDefinitions()
    {
        // BL-060 regression: two workflows sharing a HierarchicalPath but with different names
        // must not collapse onto one dict entry — each tree leaf must open its own definition.
        var wfA = new WorkflowDefinition("shared:path", "Workflow A", "G", []);
        var wfB = new WorkflowDefinition("shared:path", "Workflow B", "G", []);
        var loader = LoaderWith([wfA, wfB], []);
        var vm = MakeVm(loader);
        vm.Load();
        var leaves = vm.WorkflowGroups[0].Children.OfType<WorkflowListItem>().ToList();
        leaves.Should().HaveCount(2);
        var leafA = leaves.Single(l => l.IdentityKey == wfA.IdentityKey);
        var leafB = leaves.Single(l => l.IdentityKey == wfB.IdentityKey);

        WorkflowDefinition? selected = null;
        vm.WorkflowSelected += def => selected = def;

        vm.SelectCurrentCommand.Execute(leafA);
        selected!.Name.Should().Be("Workflow A");

        vm.SelectCurrentCommand.Execute(leafB);
        selected!.Name.Should().Be("Workflow B");
    }

    // ── Hierarchical grouping ──────────────────────────────────────────────────

    [Fact]
    public void Load_GroupWithColon_ProducesNestedGroupNodes()
    {
        var wf = new WorkflowDefinition("wf1", "Task", "Year:Audit", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        vm.WorkflowGroups.Should().HaveCount(1);
        var root = vm.WorkflowGroups[0];
        root.GroupName.Should().Be("Year");
        var sub = root.Children.OfType<WorkflowGroupItem>().Single();
        sub.GroupName.Should().Be("Audit");
        sub.Children.OfType<WorkflowListItem>().Should().HaveCount(1);
    }

    [Fact]
    public void Load_HierarchicalIdWithDerivedGroup_ProducesNestedNodes()
    {
        // id="A:B:task" → derived group "A:B:task" → A > B > task > leaf
        var wf = new WorkflowDefinition("A:B:task", "Task", "A:B:task", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        var root = vm.WorkflowGroups.Single();
        root.GroupName.Should().Be("A");
        var level2 = root.Children.OfType<WorkflowGroupItem>().Single();
        level2.GroupName.Should().Be("B");
        var level3 = level2.Children.OfType<WorkflowGroupItem>().Single();
        level3.GroupName.Should().Be("task");
        level3.Children.OfType<WorkflowListItem>().Single().Name.Should().Be("Task");
    }

    [Fact]
    public void Load_DerivedGroup_TwoSegmentId_ProducesFullTwoLevelTree()
    {
        // id="RefYear2025:Phase 0", derived group "RefYear2025:Phase 0" → 2 group levels + leaf
        var wf = new WorkflowDefinition("RefYear2025:Phase 0", "Some Task", "RefYear2025:Phase 0", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        var root = vm.WorkflowGroups.Single();
        root.GroupName.Should().Be("RefYear2025");
        var sub = root.Children.OfType<WorkflowGroupItem>().Single();
        sub.GroupName.Should().Be("Phase 0");
        sub.Children.OfType<WorkflowListItem>().Single().Name.Should().Be("Some Task");
    }

    [Fact]
    public void Load_DerivedGroup_FourSegmentId_ProducesFullFourLevelTree()
    {
        // id="A:B:C:task", derived group "A:B:C:task" → 4 group levels + leaf
        var wf = new WorkflowDefinition("A:B:C:task", "My Task", "A:B:C:task", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        var root = vm.WorkflowGroups.Single();
        root.GroupName.Should().Be("A");
        var l2 = root.Children.OfType<WorkflowGroupItem>().Single();
        l2.GroupName.Should().Be("B");
        var l3 = l2.Children.OfType<WorkflowGroupItem>().Single();
        l3.GroupName.Should().Be("C");
        var l4 = l3.Children.OfType<WorkflowGroupItem>().Single();
        l4.GroupName.Should().Be("task");
        l4.Children.OfType<WorkflowListItem>().Single().Name.Should().Be("My Task");
    }

    [Fact]
    public void Load_NullName_FallsBackToIdLastSegment()
    {
        // name=null → leaf label falls back to last segment of id
        var wf = new WorkflowDefinition("A:B:Phase 1", null!, "A:B:Phase 1", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        var root = vm.WorkflowGroups.Single();
        root.GroupName.Should().Be("A");
        var l2 = root.Children.OfType<WorkflowGroupItem>().Single();
        l2.GroupName.Should().Be("B");
        var l3 = l2.Children.OfType<WorkflowGroupItem>().Single();
        l3.GroupName.Should().Be("Phase 1");
        l3.Children.OfType<WorkflowListItem>().Single().Name.Should().Be("Phase 1");
    }

    [Fact]
    public void Load_EmptyName_FallsBackToIdLastSegment()
    {
        // name="" → leaf label falls back to last segment of id
        var wf = new WorkflowDefinition("A:B:Phase 1", "", "A:B:Phase 1", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        var root = vm.WorkflowGroups.Single();
        root.GroupName.Should().Be("A");
        var l2 = root.Children.OfType<WorkflowGroupItem>().Single();
        l2.GroupName.Should().Be("B");
        var l3 = l2.Children.OfType<WorkflowGroupItem>().Single();
        l3.GroupName.Should().Be("Phase 1");
        l3.Children.OfType<WorkflowListItem>().Single().Name.Should().Be("Phase 1");
    }

    [Fact]
    public void Load_GroupWithSpacesInSegments_ProducesFullTwoLevelTree()
    {
        // Regression: "ITRQ RefYear 2025:Stage 0" must produce A → B → leaf, not A → leaf
        var wf = new WorkflowDefinition("wf1", "Audit Task", "ITRQ RefYear 2025:Stage 0", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        vm.WorkflowGroups.Should().HaveCount(1);
        var root = vm.WorkflowGroups[0];
        root.GroupName.Should().Be("ITRQ RefYear 2025");
        var sub = root.Children.OfType<WorkflowGroupItem>().Single();
        sub.GroupName.Should().Be("Stage 0");
        sub.Children.OfType<WorkflowListItem>().Single().Name.Should().Be("Audit Task");
    }

    [Fact]
    public void Load_ThreeLevelGroup_ProducesFullThreeLevelTree()
    {
        // "A:B:C" must produce A → B → C → leaf (not collapsed or missing intermediate levels)
        var wf = new WorkflowDefinition("wf1", "Deep Task", "A:B:C", []);
        var loader = LoaderWith([wf], []);
        var vm = MakeVm(loader);

        vm.Load();

        var root = vm.WorkflowGroups.Single();
        root.GroupName.Should().Be("A");
        var level2 = root.Children.OfType<WorkflowGroupItem>().Single();
        level2.GroupName.Should().Be("B");
        var level3 = level2.Children.OfType<WorkflowGroupItem>().Single();
        level3.GroupName.Should().Be("C");
        level3.Children.OfType<WorkflowListItem>().Single().Name.Should().Be("Deep Task");
    }

    [Fact]
    public void Load_ResetsFailureDetailsToCollapsed()
    {
        var failure = new WorkflowLoadFailure(@"C:\some\path\bad.json", "Unexpected token");
        var loader = LoaderWith([], [failure]);
        var vm = MakeVm(loader);

        vm.Load();
        vm.ShowFailureDetails = true;

        vm.Load();

        vm.ShowFailureDetails.Should().BeFalse();
    }

    [Fact]
    public void Load_FolderIsMissing_ShowsAnEmptyList_AndNamesTheFolder()
    {
        var loader = Substitute.For<IWorkflowLoader>();
        loader.LoadAll().Returns(
            _ => new WorkflowLoadResult([new WorkflowDefinition("G", "One", "G", [])], [new WorkflowLoadFailure(@"C:\x\bad.json", "x")]),
            _ => throw new DirectoryNotFoundException(@"Workflow directory not found: 'C:\x\workflows'."),
            _ => new WorkflowLoadResult([], []));
        var vm = MakeVm(loader);
        vm.Load();
        vm.HasFailureDetails.Should().BeTrue();

        vm.Load();

        vm.WorkflowGroups.Should().BeEmpty();
        vm.HasFailures.Should().BeTrue();
        vm.HasFailureDetails.Should().BeFalse("there is no list of files");
        vm.FailureSummary.Should().Contain(@"'C:\x\workflows'");

        vm.Load();
        vm.HasFailures.Should().BeFalse();
        vm.FailureSummary.Should().BeEmpty();
    }
}
