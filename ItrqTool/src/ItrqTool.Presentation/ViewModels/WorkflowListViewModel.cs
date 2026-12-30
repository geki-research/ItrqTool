using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItrqTool.Application.Editing;
using ItrqTool.Domain;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.UIModels;

namespace ItrqTool.Presentation.ViewModels;

public partial class WorkflowListViewModel : ObservableObject
{
    private readonly IWorkflowLoader _loader;
    private readonly IJsonEditorService? _editor;
    private readonly string? _workflowsFolder;
    private readonly HashSet<string> _workflowFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WorkflowDefinition> _definitionsByIdentity = new();

    [ObservableProperty]
    private ObservableCollection<WorkflowGroupItem> _workflowGroups = [];

    [ObservableProperty]
    private WorkflowListItem? _selectedWorkflow;

    [ObservableProperty]
    private ObservableCollection<WorkflowLoadFailureItem> _failures = new();

    [ObservableProperty]
    private bool _hasFailures;

    /// <summary>False when the whole folder can't be read: then there is no list of files to show.</summary>
    [ObservableProperty]
    private bool _hasFailureDetails;

    [ObservableProperty]
    private bool _showFailureDetails;

    [ObservableProperty]
    private string _failureSummary = string.Empty;

    public event Action<WorkflowDefinition>? WorkflowSelected;

    public WorkflowListViewModel(
        IWorkflowLoader loader,
        IJsonEditorService? editor = null,
        string? workflowsFolder = null)
    {
        _loader = loader;
        _editor = editor;
        _workflowsFolder = workflowsFolder;
        if (_editor is not null) _editor.FileSaved += OnEditorFileSaved;
    }

    // A saved workflow file changes the list, and so does a .json saved into the workflows folder (Save as); a saved
    // configuration file needs nothing (tasks read it when they run).
    private void OnEditorFileSaved(string path)
    {
        if (!_workflowFiles.Contains(path) && !IsInWorkflowsFolder(path)) return;
        var previous = SelectedWorkflow?.IdentityKey;
        Load();
        if (previous is not null) SelectedWorkflow = FindItem(WorkflowGroups, previous);
    }

    private bool IsInWorkflowsFolder(string path)
        => !string.IsNullOrEmpty(_workflowsFolder)
           && string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)
           && string.Equals(
               Path.GetDirectoryName(Path.GetFullPath(path)),
               Path.GetFullPath(_workflowsFolder).TrimEnd(Path.DirectorySeparatorChar),
               StringComparison.OrdinalIgnoreCase);

    private static WorkflowListItem? FindItem(IEnumerable<WorkflowGroupItem> groups, string identityKey)
    {
        foreach (var group in groups)
        {
            foreach (var child in group.Children)
            {
                if (child is WorkflowListItem item && item.IdentityKey == identityKey) return item;
                if (child is WorkflowGroupItem sub && FindItem([sub], identityKey) is { } found) return found;
            }
        }

        return null;
    }

    public void Load()
    {
        _definitionsByIdentity.Clear();
        _workflowFiles.Clear();
        WorkflowLoadResult result;
        string? folderProblem = null;
        try
        {
            result = _loader.LoadAll();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = new WorkflowLoadResult([], []);
            folderProblem = $"No workflows can be shown: {ex.Message} Correct this and start ItrqTool again.";
        }
        foreach (var wf in result.Workflows)
        {
            _definitionsByIdentity[wf.IdentityKey] = wf;
            if (wf.SourceFilePath is not null) _workflowFiles.Add(wf.SourceFilePath);
        }

        var items = result.Workflows
            .Select(wf => new WorkflowListItem(
                wf.IdentityKey,
                string.IsNullOrWhiteSpace(wf.Name) ? wf.HierarchicalPath.Split(':').Last() : wf.Name,
                wf.Group))
            .ToList();

        WorkflowGroups = new ObservableCollection<WorkflowGroupItem>(BuildTree(items));
        SelectedWorkflow = null;

        Failures.Clear();
        foreach (var failure in result.Failures)
        {
            Failures.Add(new WorkflowLoadFailureItem(
                Path.GetFileName(failure.FilePath),
                failure.ErrorMessage)
            {
                FilePath = failure.FilePath
            });
            _workflowFiles.Add(failure.FilePath);
        }
        HasFailureDetails = Failures.Count > 0;
        HasFailures = HasFailureDetails || folderProblem is not null;
        FailureSummary = folderProblem ?? Failures.Count switch
        {
            0 => string.Empty,
            1 => "1 workflow file failed to load.",
            _ => $"{Failures.Count} workflow files failed to load."
        };
        ShowFailureDetails = false;
    }

    // The parameter is the tree's SelectedItem, which can also be a group node (WPF selects the first node when the list
    // is reloaded), so it is typed object: a typed command would throw on a group node and end the application.
    [RelayCommand(CanExecute = nameof(CanSelect))]
    private void SelectCurrent(object? item)
    {
        var target = item as WorkflowListItem ?? SelectedWorkflow;
        if (target is null) return;
        if (_definitionsByIdentity.TryGetValue(target.IdentityKey, out var def))
            WorkflowSelected?.Invoke(def);
    }

    private bool CanSelect() => SelectedWorkflow is not null;

    [RelayCommand(CanExecute = nameof(CanEditWorkflowFile))]
    private void EditWorkflowFile()
    {
        if (_editor is null || SelectedWorkflow is null) return;
        if (_definitionsByIdentity.TryGetValue(SelectedWorkflow.IdentityKey, out var def)
            && def.SourceFilePath is not null)
            _editor.Open(def.SourceFilePath, EditorFileRole.Workflow, null);
    }

    private bool CanEditWorkflowFile() => _editor is not null && SelectedWorkflow is not null;

    [RelayCommand]
    private void EditFailedFile(WorkflowLoadFailureItem? item)
    {
        if (_editor is null || item is null || string.IsNullOrEmpty(item.FilePath)) return;
        _editor.Open(item.FilePath, EditorFileRole.Workflow, null);
    }

    [RelayCommand]
    private void ToggleFailureDetails() => ShowFailureDetails = !ShowFailureDetails;

    partial void OnSelectedWorkflowChanged(WorkflowListItem? value)
    {
        SelectCurrentCommand.NotifyCanExecuteChanged();
        EditWorkflowFileCommand.NotifyCanExecuteChanged();
    }

    private static List<WorkflowGroupItem> BuildTree(List<WorkflowListItem> items)
    {
        var rootNodes = new Dictionary<string, GroupNode>(StringComparer.OrdinalIgnoreCase);
        GroupNode? ungrouped = null;

        foreach (var item in items)
        {
            if (item.Group is null)
            {
                ungrouped ??= new GroupNode("Ungrouped");
                ungrouped.Workflows.Add(item);
            }
            else
            {
                var segments = item.Group.Split(':');
                var dict = rootNodes;
                GroupNode? node = null;
                foreach (var seg in segments)
                {
                    if (!dict.TryGetValue(seg, out node))
                    {
                        node = new GroupNode(seg);
                        dict[seg] = node;
                    }
                    dict = node.SubGroups;
                }
                node!.Workflows.Add(item);
            }
        }

        var result = new List<WorkflowGroupItem>();
        result.AddRange(
            rootNodes.Values
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.ToItem()));
        if (ungrouped is not null) result.Add(ungrouped.ToItem());
        return result;
    }

    private sealed class GroupNode(string name)
    {
        public string Name { get; } = name;
        public Dictionary<string, GroupNode> SubGroups { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<WorkflowListItem> Workflows { get; } = [];

        public WorkflowGroupItem ToItem() => new(
            Name,
            [.. SubGroups.Values
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.ToItem())],
            [.. Workflows.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase)]);
    }
}
