using CommunityToolkit.Mvvm.ComponentModel;
using ItrqTool.Domain;

namespace ItrqTool.Presentation.ViewModels;

public partial class ShellViewModel : ObservableObject
{
    private readonly WorkflowListViewModel _listVm;
    private readonly WorkflowRunViewModel _runVm;

    [ObservableProperty]
    private ObservableObject _currentViewModel;

    public ShellViewModel(WorkflowListViewModel listVm, WorkflowRunViewModel runVm)
    {
        _listVm = listVm;
        _runVm = runVm;

        _listVm.WorkflowSelected += OnWorkflowSelected;
        _runVm.BackRequested += OnBackRequested;

        _currentViewModel = _listVm;
        _listVm.Load();
    }

    /// <summary>True while a task runs or its result is being shown; the main window discards clicks and keys then.</summary>
    public bool IsTaskRunning => _runVm.IsTaskRunning;

    /// <summary>The task that is working right now, or null.</summary>
    public string? RunningTaskName => _runVm.RunningTaskName;

    private void OnWorkflowSelected(WorkflowDefinition definition)
    {
        _runVm.InitializeFor(definition);
        CurrentViewModel = _runVm;
    }

    private void OnBackRequested()
    {
        _listVm.Load();
        CurrentViewModel = _listVm;
    }
}
