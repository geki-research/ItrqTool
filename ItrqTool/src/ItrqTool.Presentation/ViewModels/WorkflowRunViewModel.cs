using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItrqTool.Application;
using ItrqTool.Application.Editing;
using ItrqTool.Domain;
using ItrqTool.Presentation.Logging;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.UIModels;
using Microsoft.Extensions.Logging;

namespace ItrqTool.Presentation.ViewModels;

public partial class WorkflowRunViewModel : ObservableObject
{
    private readonly WorkflowSessionFactory _sessionFactory;
    private readonly IUiLogSink _logSink;
    private readonly IFileDialogService? _dialogs;
    private readonly IJsonEditorService? _editor;

    private WorkflowSession? _session;
    private WorkflowDefinition? _definition;
    private IReadOnlyList<TaskNode> _order = Array.Empty<TaskNode>();
    private readonly Dictionary<string, int> _indexLookup = new();

    [ObservableProperty]
    private string _workflowName = string.Empty;

    [ObservableProperty]
    private string _workflowChangedBanner = string.Empty;

    [ObservableProperty]
    private bool _hasWorkflowChangedBanner;

    [ObservableProperty]
    private ObservableCollection<TaskRowItem> _tasks = new();

    [ObservableProperty]
    private string _runButtonLabel = "Run";

    [ObservableProperty]
    private bool _canRun;

    [ObservableProperty]
    private TaskRowItem? _selectedTask;

    [ObservableProperty]
    private string _selectedTaskDisplayName = string.Empty;

    [ObservableProperty]
    private ObservableCollection<TaskParameterItem> _selectedTaskParameters = new();

    partial void OnSelectedTaskChanged(TaskRowItem? value)
    {
        if (value is null || !_indexLookup.TryGetValue(value.TaskId, out int index))
        {
            SelectedTaskDisplayName = string.Empty;
            SelectedTaskParameters.Clear();
            return;
        }
        var node = _order[index];
        SelectedTaskDisplayName = node.Id;
        SelectedTaskParameters.Clear();
        foreach (var kv in node.Parameters.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            SelectedTaskParameters.Add(MakeParameterItem(kv.Key, kv.Value));
    }

    // The value resolved like the tasks resolve a configuration path (relative → application folder); Open folder
    // shows an existing file (selected in its folder) or an existing folder in Explorer.
    private static TaskParameterItem MakeParameterItem(string key, string value)
    {
        var full = PathReference.TryGetFullPath(value, AppContext.BaseDirectory);
        var isFile = full is not null && File.Exists(full);
        var isFolder = full is not null && !isFile && Directory.Exists(full);
        var canEdit = isFile && string.Equals(Path.GetExtension(full), ".json", StringComparison.OrdinalIgnoreCase);
        return new TaskParameterItem(key, value)
        {
            ResolvedPath = canEdit ? full! : string.Empty,
            CanEdit = canEdit,
            FolderTarget = isFile || isFolder ? full! : string.Empty,
            CanOpenFolder = isFile || isFolder,
            OpenFolderToolTip = isFile ? $"Open the folder of {Path.GetFileName(full)}"
                : isFolder ? $"Open {full}"
                : full is null ? "Not a path" : $"Not found: {full}",
        };
    }

    public IUiLogSink LogSink => _logSink;
    public string? SessionWorkingDirectory => _session?.WorkingDirectory;

    public event Action? BackRequested;

    public WorkflowRunViewModel(
        WorkflowSessionFactory sessionFactory,
        IUiLogSink logSink,
        IFileDialogService? dialogs = null,
        IJsonEditorService? editor = null)
    {
        _sessionFactory = sessionFactory;
        _logSink = logSink;
        _dialogs = dialogs;
        _editor = editor;
        if (_editor is not null) _editor.FileSaved += OnEditorFileSaved;
    }

    // The run uses the definition loaded earlier; a saved change to its file is only picked up on the list.
    private void OnEditorFileSaved(string path)
    {
        if (_definition?.SourceFilePath is { } source && string.Equals(source, path, StringComparison.OrdinalIgnoreCase))
        {
            WorkflowChangedBanner = "The workflow file was changed. Go back to the list to load it.";
            HasWorkflowChangedBanner = true;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditWorkflowFile))]
    private void EditWorkflowFile()
    {
        if (_editor is not null && _definition?.SourceFilePath is { } path)
            _editor.Open(path, EditorFileRole.Workflow, null);
    }

    private bool CanEditWorkflowFile() => _editor is not null && _definition?.SourceFilePath is not null;

    [RelayCommand]
    private void EditParameterFile(TaskParameterItem? item)
    {
        if (_editor is null || item is null || !item.CanEdit) return;
        _editor.Open(item.ResolvedPath, EditorFileRole.Config, item.Key);
    }

    [RelayCommand]
    private void OpenParameterFolder(TaskParameterItem? item)
    {
        if (_dialogs is null || item is null || !item.CanOpenFolder) return;
        _dialogs.RevealInExplorer(item.FolderTarget);
    }

    public void InitializeFor(WorkflowDefinition definition)
    {
        _logSink.Clear();
        _definition = definition;
        WorkflowChangedBanner = string.Empty;
        HasWorkflowChangedBanner = false;
        WorkflowName = definition.Name;
        _session = _sessionFactory.Create(definition);
        _order = new WorkflowGraph(definition).GetTopologicalOrder();

        _indexLookup.Clear();
        Tasks.Clear();

        for (int i = 0; i < _order.Count; i++)
        {
            var node = _order[i];
            _indexLookup[node.Id] = i;
            Tasks.Add(new TaskRowItem(
                TaskId: node.Id,
                DisplayName: node.Id,
                Status: TaskRowStatus.Pending,
                Duration: null));
        }

        SelectedTask = null;

        if (_order.Count == 0)
        {
            RunButtonLabel = "No tasks to run";
            CanRun = false;
        }
        else
        {
            SyncFromSession();
        }

        OpenWorkingFolderCommand.NotifyCanExecuteChanged();
        EditWorkflowFileCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => BackRequested?.Invoke();

    private bool CanGoBack() => _session is null || _session.Status != WorkflowSessionStatus.Running;

    [RelayCommand]
    private void CopyLog()
    {
        var text = string.Join(Environment.NewLine, _logSink.Entries.Select(e =>
            $"{e.Timestamp:yyyy-MM-dd HH:mm:ss} [{e.Level}] {e.ShortCategory}: {e.Message}"));
        System.Windows.Clipboard.SetText(text);
    }

    [RelayCommand(CanExecute = nameof(CanOpenWorkingFolder))]
    private void OpenWorkingFolder()
    {
        if (_session is null) return;
        var path = _session.WorkingDirectory;
        Directory.CreateDirectory(path);
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = false
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Failed to open working folder: {ex.Message}");
        }
    }

    private bool CanOpenWorkingFolder() => _session is not null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunTaskAsync()
    {
        if (_session is null) return;

        int runningIndex = _session.CurrentIndex;

        Tasks[runningIndex] = Tasks[runningIndex] with { Status = TaskRowStatus.Running };
        CanRun = false;
        RunTaskCommand.NotifyCanExecuteChanged();
        RunButtonLabel = "Running…";
        BackCommand.NotifyCanExecuteChanged();
        await LetWindowRepaintAsync();

        var result = await _session.RunCurrentTaskAsync(CancellationToken.None);

        Tasks[runningIndex] = Tasks[runningIndex] with
        {
            Status = result.Succeeded ? TaskRowStatus.Completed : TaskRowStatus.Failed,
            Duration = FormatDuration(result.Duration),
            HasWarnings = result.Succeeded && result.Messages.Any(m => m.Severity != MessageSeverity.Info)
        };

        AppendResultToLog(result);
        // Re-select so the parameter rows are rebuilt (a folder created by the step becomes available).
        SelectedTask = null;
        SelectedTask = Tasks[runningIndex];

        SyncFromSession();
        BackCommand.NotifyCanExecuteChanged();
    }

    // Tasks run on the UI thread, so without this the window would freeze before it shows the running state.
    // Loaded comes after Render but before Input: the window repaints, yet no click is handled in between.
    private static async Task LetWindowRepaintAsync()
    {
        if (SynchronizationContext.Current is DispatcherSynchronizationContext)
            await Dispatcher.Yield(DispatcherPriority.Loaded);
    }

    private void AppendResultToLog(TaskResult result)
    {
        _logSink.Add(new LogEntry(
            DateTimeOffset.Now,
            LogLevel.None,
            "Result",
            "Result",
            "────────────────────────────────────────"));
        foreach (var msg in result.Messages)
        {
            _logSink.Add(new LogEntry(
                msg.Timestamp,
                msg.Severity switch
                {
                    MessageSeverity.Warning => LogLevel.Warning,
                    MessageSeverity.Error => LogLevel.Error,
                    _ => LogLevel.Information
                },
                "Result",
                "Result",
                msg.Text));
        }
    }

    private void SyncFromSession()
    {
        if (_session is null) return;

        for (int i = 0; i < _order.Count; i++)
        {
            var target = ComputeStatus(i);
            var existing = Tasks[i];
            if (existing.Status != target)
                Tasks[i] = existing with { Status = target };
        }

        RunButtonLabel = _session.Status switch
        {
            WorkflowSessionStatus.ReadyToRun => "Run first task",
            WorkflowSessionStatus.AwaitingReview => "Run next task",
            WorkflowSessionStatus.Running => "Running…",
            WorkflowSessionStatus.Completed => "Workflow completed",
            WorkflowSessionStatus.Failed => "Workflow failed",
            _ => RunButtonLabel
        };

        CanRun = (_session.Status == WorkflowSessionStatus.ReadyToRun ||
                  _session.Status == WorkflowSessionStatus.AwaitingReview) &&
                 _order.Count > 0;
        RunTaskCommand.NotifyCanExecuteChanged();
    }

    private TaskRowStatus ComputeStatus(int i)
    {
        if (_session is null) return TaskRowStatus.Pending;
        if (i < _session.CurrentIndex) return TaskRowStatus.Completed;
        if (i > _session.CurrentIndex) return TaskRowStatus.Pending;
        return _session.Status switch
        {
            WorkflowSessionStatus.Running => TaskRowStatus.Running,
            WorkflowSessionStatus.Failed => TaskRowStatus.Failed,
            _ => TaskRowStatus.Ready
        };
    }

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalSeconds < 60)
            return $"{duration.TotalSeconds:0.00}s";
        var minutes = (int)duration.TotalMinutes;
        var seconds = duration.Seconds;
        return $"{minutes}m {seconds:00}s";
    }
}
