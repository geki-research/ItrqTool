using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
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
        // Alt+F4 becomes a close message; OnClosing decides about it.
        var isAltF4 = e.Key == Key.System && e.SystemKey == Key.F4;
        if ((_shell.IsTaskRunning && !isAltF4) || (e.Key == Key.Enter && IsHeldDown())) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }

    // The flag Windows sets in the key message. KeyEventArgs.IsRepeat is also true for a new key press when the key-up of
    // the last one went to another window, e.g. to a message box that opened meanwhile.
    private static bool IsHeldDown()
        => (ComponentDispatcher.CurrentKeyboardMessage.lParam.ToInt64() & 0x4000_0000) != 0;

    // Closing the application closes the JSON editor too: ask about its unsaved tabs first (Cancel keeps both open).
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!MayCloseDespiteTask() || (_editor is not null && !_editor.ConfirmCloseAll())) e.Cancel = true;
        base.OnClosing(e);
    }

    private bool MayCloseDespiteTask()
    {
        if (!_shell.IsTaskRunning) return true;
        // This close click waited while the window was frozen: either no task is working any more, or the task lets the
        // window react again for a moment, e.g. while it writes its report. It is discarded like the other clicks, or the
        // window would be gone before the user sees the result.
        if (_shell.RunningTaskName is not { } task || WaitedInTheQueue()) return false;
        return _dialogs is not null && _dialogs.Confirm(
            "Task still running",
            $"Task '{task}' is still running. If you close the application now, its output may be incomplete.\n\nClose anyway?",
            defaultYes: false);
    }

    // True when the message being handled was sent half a second ago or earlier: the window could not react to it then.
    private static bool WaitedInTheQueue() => unchecked((uint)Environment.TickCount - (uint)GetMessageTime()) >= 500;

    [DllImport("user32")]
    private static extern int GetMessageTime();
}
