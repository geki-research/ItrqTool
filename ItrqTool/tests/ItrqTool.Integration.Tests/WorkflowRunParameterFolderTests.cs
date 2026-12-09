using System.IO;
using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation;
using ItrqTool.Presentation.Logging;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.UIModels;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Integration.Tests;

/// <summary>Open folder in the run view's Parameters tab.</summary>
public sealed class WorkflowRunParameterFolderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ItrqTool-param-folder-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();

    public WorkflowRunParameterFolderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private WorkflowRunViewModel MakeVm(IFileDialogService? dialogs)
    {
        var factory = new WorkflowSessionFactory(
            Path.Combine(_dir, "data"), Substitute.For<ITaskRegistry>(), NullLogger<WorkflowSession>.Instance);
        return new WorkflowRunViewModel(factory, new UiLogSink(null), dialogs);
    }

    private static WorkflowDefinition Workflow(IReadOnlyDictionary<string, string> parameters)
    {
        var node = new TaskNode("t1", "NoOp", new Dictionary<string, TaskOutputRef>(), new Dictionary<string, string>())
        {
            Parameters = parameters,
        };
        return new WorkflowDefinition("wf", "wf", null, [node]);
    }

    private Dictionary<string, TaskParameterItem> Select(WorkflowRunViewModel vm, IReadOnlyDictionary<string, string> parameters)
    {
        vm.InitializeFor(Workflow(parameters));
        vm.SelectedTask = vm.Tasks[0];
        return vm.SelectedTaskParameters.ToDictionary(p => p.Key);
    }

    private string File_(string name)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "{}");
        return path;
    }

    [Fact]
    public void ExistingFiles_OfAnyType_CanOpenTheirFolder_WithTheFileSelected()
    {
        var xlsx = File_("template.xlsx");
        var json = File_("config.json");
        var vm = MakeVm(_dialogs);

        var items = Select(vm, new Dictionary<string, string> { ["sourcePath"] = xlsx, ["configurationFullFilename"] = json });

        items["sourcePath"].CanOpenFolder.Should().BeTrue();
        items["sourcePath"].FolderTarget.Should().Be(xlsx);
        items["sourcePath"].OpenFolderToolTip.Should().Be("Open the folder of template.xlsx");
        items["configurationFullFilename"].CanOpenFolder.Should().BeTrue();

        vm.OpenParameterFolderCommand.Execute(items["sourcePath"]);
        vm.OpenParameterFolderCommand.Execute(items["configurationFullFilename"]);

        _dialogs.Revealed.Should().Equal(xlsx, json);
    }

    [Fact]
    public void ExistingFolder_OpensThatFolder()
    {
        var folder = Path.Combine(_dir, "output");
        Directory.CreateDirectory(folder);
        var vm = MakeVm(_dialogs);

        var item = Select(vm, new Dictionary<string, string> { ["destinationFolder"] = folder })["destinationFolder"];

        item.CanOpenFolder.Should().BeTrue();
        item.FolderTarget.Should().Be(folder);
        item.OpenFolderToolTip.Should().Be("Open " + folder);
        vm.OpenParameterFolderCommand.Execute(item);
        _dialogs.Revealed.Should().Equal(folder);
    }

    [Fact]
    public void RelativeValue_IsResolvedAgainstTheApplicationDirectory()
    {
        var relative = Path.Combine("param-folder-test-" + Guid.NewGuid().ToString("N"), "inputs");
        var absolute = Path.Combine(AppContext.BaseDirectory, relative);
        Directory.CreateDirectory(absolute);
        try
        {
            var vm = MakeVm(_dialogs);

            var item = Select(vm, new Dictionary<string, string> { ["sourcePath"] = relative })["sourcePath"];

            item.FolderTarget.Should().Be(Path.GetFullPath(absolute));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(absolute)!, recursive: true);
        }
    }

    [Fact]
    public void MissingBlankOrInvalidPaths_CannotOpenAFolder_AndTheCommandDoesNothing()
    {
        var missing = Path.Combine(_dir, "sample-output", "run");
        var vm = MakeVm(_dialogs);

        var items = Select(vm, new Dictionary<string, string>
        {
            ["destinationFolder"] = missing,
            ["blank"] = "  ",
            ["invalid"] = "a\0b",
        });

        items.Values.Should().OnlyContain(i => !i.CanOpenFolder && i.FolderTarget.Length == 0);
        items["destinationFolder"].OpenFolderToolTip.Should().Be("Not found: " + missing);
        items["blank"].OpenFolderToolTip.Should().Be("Not a path");
        items["invalid"].OpenFolderToolTip.Should().Be("Not a path");
        foreach (var item in items.Values) vm.OpenParameterFolderCommand.Execute(item);
        _dialogs.Revealed.Should().BeEmpty();
    }

    [Fact]
    public void AFolderCreatedLater_BecomesAvailable_WhenTheTaskIsSelectedAgain()
    {
        var destination = Path.Combine(_dir, "sample-output");
        var vm = MakeVm(_dialogs);
        Select(vm, new Dictionary<string, string> { ["destinationFolder"] = destination })["destinationFolder"]
            .CanOpenFolder.Should().BeFalse();

        Directory.CreateDirectory(destination); // what the export does
        vm.SelectedTask = null;
        vm.SelectedTask = vm.Tasks[0]; // what a finished run step does

        vm.SelectedTaskParameters.Single().CanOpenFolder.Should().BeTrue();
    }

    [Fact]
    public void WithoutADialogService_TheCommandDoesNothing()
    {
        var vm = MakeVm(dialogs: null);
        var item = Select(vm, new Dictionary<string, string> { ["destinationFolder"] = _dir })["destinationFolder"];

        var act = () => vm.OpenParameterFolderCommand.Execute(item);

        act.Should().NotThrow();
    }

    [Fact]
    public void Composition_GivesTheRunViewModelTheDialogService()
    {
        var services = new ServiceCollection();
        services.AddItrqToolServices(Path.Combine(_dir, "workflows"), Path.Combine(_dir, "data"));
        using var sp = services.BuildServiceProvider();

        var vm = sp.GetRequiredService<WorkflowRunViewModel>();

        typeof(WorkflowRunViewModel).GetField("_dialogs", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(vm).Should().BeOfType<FileDialogService>();
    }

    [Fact]
    public void BindableSurface_HasNoDomainTypes()
    {
        var offenders = new[] { typeof(TaskParameterItem), typeof(WorkflowRunViewModel) }
            .SelectMany(t => t.GetProperties().Select(p => (t, p)))
            .Where(x => x.p.PropertyType.Namespace?.StartsWith("ItrqTool.Domain", StringComparison.Ordinal) == true)
            .Select(x => $"{x.t.Name}.{x.p.Name}");

        offenders.Should().BeEmpty();
    }
}
