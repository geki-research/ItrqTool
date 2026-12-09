using System.IO;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Application.Editing;
using ItrqTool.Domain;
using ItrqTool.Infrastructure;
using ItrqTool.Presentation;
using ItrqTool.Presentation.Logging;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.UIModels;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Integration.Tests;

public sealed class JsonEditorEntryPointTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-editor-entry-tests", Guid.NewGuid().ToString("N"));
    private readonly IJsonEditorService _editor = Substitute.For<IJsonEditorService>();

    public JsonEditorEntryPointTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static WorkflowDefinition Workflow(string name, string? file, IReadOnlyDictionary<string, string>? parameters = null)
    {
        var node = new TaskNode("t1", "NoOp", new Dictionary<string, TaskOutputRef>(), new Dictionary<string, string>())
        {
            Parameters = parameters ?? new Dictionary<string, string>(),
        };
        return new WorkflowDefinition(name, name, null, [node]) { SourceFilePath = file };
    }

    private static IWorkflowLoader Loader(IReadOnlyList<WorkflowDefinition> workflows, IReadOnlyList<WorkflowLoadFailure>? failures = null)
    {
        var loader = Substitute.For<IWorkflowLoader>();
        loader.LoadAll().Returns(new WorkflowLoadResult(workflows, failures ?? []));
        return loader;
    }

    private WorkflowRunViewModel MakeRunVm(IJsonEditorService? editor)
    {
        var factory = new WorkflowSessionFactory(
            Path.Combine(_dir, "data"), Substitute.For<ITaskRegistry>(), NullLogger<WorkflowSession>.Instance);
        return new WorkflowRunViewModel(factory, new UiLogSink(null), dialogs: null, editor);
    }

    // ── List view model ───────────────────────────────────────────────────────

    [Fact]
    public void List_EditWorkflowFile_OpensTheSelectedWorkflowsFile_AsWorkflow()
    {
        var vm = new WorkflowListViewModel(Loader([Workflow("wf1", @"C:\wf\wf1.json")]), _editor);
        vm.Load();

        vm.EditWorkflowFileCommand.CanExecute(null).Should().BeFalse(because: "nothing is selected");
        vm.SelectedWorkflow = vm.WorkflowGroups[0].Children.OfType<WorkflowListItem>().First();
        vm.EditWorkflowFileCommand.CanExecute(null).Should().BeTrue();
        vm.EditWorkflowFileCommand.Execute(null);

        _editor.Received(1).Open(@"C:\wf\wf1.json", EditorFileRole.Workflow, null);
    }

    [Fact]
    public void List_WithoutAnEditor_CannotEdit()
    {
        var vm = new WorkflowListViewModel(Loader([Workflow("wf1", @"C:\wf\wf1.json")]));
        vm.Load();
        vm.SelectedWorkflow = vm.WorkflowGroups[0].Children.OfType<WorkflowListItem>().First();

        vm.EditWorkflowFileCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public void List_FailureRow_CarriesTheFilePath_AndEditOpensIt()
    {
        var vm = new WorkflowListViewModel(Loader([], [new WorkflowLoadFailure(@"C:\wf\bad.json", "oops")]), _editor);
        vm.Load();

        vm.Failures[0].FilePath.Should().Be(@"C:\wf\bad.json");
        vm.EditFailedFileCommand.Execute(vm.Failures[0]);

        _editor.Received(1).Open(@"C:\wf\bad.json", EditorFileRole.Workflow, null);
    }

    [Fact]
    public void List_ReloadsWhenAWorkflowFileWasSaved_NotForOtherFiles()
    {
        var loader = Loader([Workflow("wf1", @"C:\wf\wf1.json")], [new WorkflowLoadFailure(@"C:\wf\bad.json", "oops")]);
        var vm = new WorkflowListViewModel(loader, _editor);
        vm.Load();
        loader.ClearReceivedCalls();

        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\CONFIG\clq-v02-validation-config.json");
        loader.DidNotReceive().LoadAll();

        _editor.FileSaved += Raise.Event<Action<string>>(@"c:\wf\WF1.json");
        loader.Received(1).LoadAll();

        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\wf\bad.json");
        loader.Received(2).LoadAll();
    }

    [Fact]
    public void List_AfterAWorkflowFileWasSaved_ReselectsThePreviousWorkflow()
    {
        var loader = Loader([Workflow("wf1", @"C:\wf\wf1.json"), Workflow("wf2", @"C:\wf\wf2.json")]);
        var vm = new WorkflowListViewModel(loader, _editor);
        vm.Load();
        var second = vm.WorkflowGroups.SelectMany(g => g.Children.OfType<WorkflowListItem>()).Last();
        vm.SelectedWorkflow = second;

        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\wf\wf1.json");

        vm.SelectedWorkflow.Should().NotBeNull();
        vm.SelectedWorkflow!.IdentityKey.Should().Be(second.IdentityKey);
    }

    // ── Run view model ────────────────────────────────────────────────────────

    [Fact]
    public void Run_ParameterItems_KnowTheResolvedPath_AndWhetherTheyCanBeEdited()
    {
        var json = Path.Combine(_dir, "cfg.json");
        File.WriteAllText(json, "{}");
        var text = Path.Combine(_dir, "notes.txt");
        File.WriteAllText(text, "x");
        var vm = MakeRunVm(_editor);
        vm.InitializeFor(Workflow("wf", null, new Dictionary<string, string>
        {
            ["cfg"] = json,
            ["missing"] = Path.Combine(_dir, "missing.json"),
            ["notes"] = text,
            ["plain"] = "true",
            ["blank"] = "",
        }));

        vm.SelectedTask = vm.Tasks[0];

        var items = vm.SelectedTaskParameters.ToDictionary(p => p.Key);
        items["cfg"].CanEdit.Should().BeTrue();
        items["cfg"].ResolvedPath.Should().Be(json);
        items["missing"].CanEdit.Should().BeFalse();
        items["notes"].CanEdit.Should().BeFalse();
        items["plain"].CanEdit.Should().BeFalse();
        items["blank"].CanEdit.Should().BeFalse();
    }

    [Fact]
    public void Run_RelativeParameter_IsResolvedAgainstTheApplicationDirectory()
    {
        var relative = Path.Combine("configs-editor-test", "cfg.json");
        var absolute = Path.Combine(AppContext.BaseDirectory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
        File.WriteAllText(absolute, "{}");
        try
        {
            var vm = MakeRunVm(_editor);
            vm.InitializeFor(Workflow("wf", null, new Dictionary<string, string> { ["configurationFullFilename"] = relative }));

            vm.SelectedTask = vm.Tasks[0];

            vm.SelectedTaskParameters.Single().ResolvedPath.Should().Be(absolute);
            vm.EditParameterFileCommand.Execute(vm.SelectedTaskParameters.Single());
            _editor.Received(1).Open(absolute, EditorFileRole.Config, "configurationFullFilename");
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(absolute)!, recursive: true);
        }
    }

    [Fact]
    public void Run_EditParameterFile_IgnoresItemsThatCannotBeEdited()
    {
        var vm = MakeRunVm(_editor);

        vm.EditParameterFileCommand.Execute(new TaskParameterItem("a", "b"));

        _editor.DidNotReceiveWithAnyArgs().Open(default!, default, default);
    }

    [Fact]
    public void Run_EditWorkflowFile_OpensTheCurrentWorkflowsFile()
    {
        var vm = MakeRunVm(_editor);

        vm.EditWorkflowFileCommand.CanExecute(null).Should().BeFalse();
        vm.InitializeFor(Workflow("wf", @"C:\wf\wf.json"));
        vm.EditWorkflowFileCommand.CanExecute(null).Should().BeTrue();
        vm.EditWorkflowFileCommand.Execute(null);

        _editor.Received(1).Open(@"C:\wf\wf.json", EditorFileRole.Workflow, null);
    }

    [Fact]
    public void Run_ShowsABanner_WhenTheCurrentWorkflowFileIsSaved_AndClearsItOnTheNextWorkflow()
    {
        var vm = MakeRunVm(_editor);
        vm.InitializeFor(Workflow("wf", @"C:\wf\wf.json"));

        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\wf\other.json");
        vm.HasWorkflowChangedBanner.Should().BeFalse();

        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\WF\wf.json");
        vm.HasWorkflowChangedBanner.Should().BeTrue();
        vm.WorkflowChangedBanner.Should().Be("The workflow file was changed. Go back to the list to load it.");

        vm.InitializeFor(Workflow("wf2", @"C:\wf\wf2.json"));
        vm.HasWorkflowChangedBanner.Should().BeFalse();
        vm.WorkflowChangedBanner.Should().BeEmpty();
    }

    // ── Composition ───────────────────────────────────────────────────────────

    [Fact]
    public void Composition_ResolvesTheEditorServices()
    {
        var services = new ServiceCollection();
        services.AddItrqToolServices("workflows-unused", "data-unused");
        using var sp = services.BuildServiceProvider();

        sp.GetRequiredService<IEditableTextFileStore>().Should().BeOfType<TextFileStore>();
        sp.GetRequiredService<IFileDialogService>().Should().BeOfType<FileDialogService>();
        sp.GetRequiredService<IJsonEditorService>().Should().BeOfType<JsonEditorWindowService>()
            .And.BeSameAs(sp.GetRequiredService<IJsonEditorService>());
        sp.GetRequiredService<Func<JsonEditorViewModel>>()().Should().NotBeNull();
        sp.GetRequiredService<JsonEditorViewModel>().Should().NotBeSameAs(sp.GetRequiredService<JsonEditorViewModel>());
        sp.GetRequiredService<WorkflowListViewModel>().Should().NotBeNull();
        sp.GetRequiredService<WorkflowRunViewModel>().Should().NotBeNull();
    }

    [Fact]
    public void List_ReloadsWhenAJsonFileIsSavedIntoTheWorkflowsFolder()
    {
        var loader = Loader([Workflow("wf1", @"C:\wf\wf1.json")]);
        var vm = new WorkflowListViewModel(loader, _editor, @"C:\wf\");
        vm.Load();
        loader.ClearReceivedCalls();

        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\wf\sub\copy.json");
        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\wf\notes.txt");
        loader.DidNotReceive().LoadAll();

        _editor.FileSaved += Raise.Event<Action<string>>(@"C:\WF\copy.json");
        loader.Received(1).LoadAll();
    }

    [Fact]
    public void ViewModels_ExposeNoDomainTypesOnTheBindableSurface()
    {
        var types = typeof(WorkflowRunViewModel).Assembly.GetTypes()
            .Where(t => t.Namespace is "ItrqTool.Presentation.ViewModels" or "ItrqTool.Presentation.UIModels" && t.IsPublic);
        var offenders = types
            .SelectMany(t => t.GetProperties().Select(p => (t, p)))
            .Where(x => x.p.PropertyType.Namespace?.StartsWith("ItrqTool.Domain", StringComparison.Ordinal) == true
                        || x.p.PropertyType.GenericTypeArguments.Any(a => a.Namespace?.StartsWith("ItrqTool.Domain", StringComparison.Ordinal) == true))
            .Select(x => $"{x.t.Name}.{x.p.Name}");

        offenders.Should().BeEmpty();
    }

    [Fact]
    public void PathReference_AgreesWithConfigPathResolver()
    {
        foreach (var value in new[] { @"configs\a.json", "configs/a.json", @"C:\abs\a.json", @"\\server\share\a.json", "", "  ", ".", "a" })
        {
            PathReference.Resolve(value, AppContext.BaseDirectory)
                .Should().Be(ItrqTool.Tasks.Configuration.ConfigPathResolver.Resolve(value), because: $"'{value}'");
        }
    }
}
