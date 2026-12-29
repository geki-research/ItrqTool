using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Presentation.Views;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _shell;
    private readonly IJsonEditorService? _editor;
    private readonly IFileDialogService? _dialogs;

    public MainWindow(ShellViewModel viewModel, IJsonEditorService? editor = null, IFileDialogService? dialogs = null)
    {
        InitializeComponent();
        DataContext = viewModel;
        _shell = viewModel;
        _editor = editor;
        _dialogs = dialogs;
    }

    // Tasks run on the UI thread, so what the user clicks or types meanwhile arrives when the task is over. It was not
    // meant for the state the window shows by then (a click on Run would start the next task unseen), so it is discarded.
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (_shell.IsTaskRunning) e.Handled = true;
        base.OnPreviewMouseDown(e);
    }

    // Run is the default button: without the second condition, holding Enter down would run one task after the other.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_shell.IsTaskRunning || (e.IsRepeat && e.Key == Key.Enter)) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }

    // Closing the application closes the JSON editor too: ask about its unsaved tabs first (Cancel keeps both open).
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!MayCloseDespiteTask() || (_editor is not null && !_editor.ConfirmCloseAll())) e.Cancel = true;
        base.OnClosing(e);
    }

    private bool MayCloseDespiteTask()
    {
        if (!_shell.IsTaskRunning) return true;
        // No task is working any more: this close click waited while the window was frozen. It is discarded like the
        // other clicks, or the window would be gone before the user sees the result.
        if (_shell.RunningTaskName is not { } task) return false;
        return _dialogs is not null && _dialogs.Confirm(
            "Task still running",
            $"Task '{task}' is still running. If you close the application now, its output may be incomplete.\n\nClose anyway?",
            defaultYes: false);
    }
}
