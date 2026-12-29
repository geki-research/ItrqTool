using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using ItrqTool.Application;
using ItrqTool.Domain;
using ItrqTool.Presentation.Logging;
using ItrqTool.Presentation.UIModels;
using ItrqTool.Presentation.ViewModels;
using ItrqTool.Presentation.Views;

namespace ItrqTool.Integration.Tests;

/// <summary>
/// The main window while a task runs. Tasks run on the UI thread, so what the user clicks or types meanwhile waits in
/// the window's message queue. The real window is shown on a separate desktop that is never displayed, and real mouse,
/// keyboard and close messages are posted to it.
/// </summary>
public sealed class RunWindowInputTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ItrqTool-run-window-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    // ── Win32 ──────────────────────────────────────────────────────────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public IntPtr Hwnd; public uint Id; public IntPtr W, L; public uint Time; public int X, Y; }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);
    [DllImport("user32", SetLastError = true)] private static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32")] private static extern bool PeekMessageW(out Msg m, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32")] private static extern bool PostMessageW(IntPtr hwnd, uint id, IntPtr w, IntPtr l);
    [DllImport("user32")] private static extern IntPtr DispatchMessageW(ref Msg m);
    [DllImport("user32")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32")] private static extern bool SetKeyboardState(byte[] state);

    // A native thread: a managed STA thread already owns a COM window, so its desktop can't be changed.
    private delegate uint ThreadBody(IntPtr argument);
    [DllImport("kernel32")] private static extern IntPtr CreateThread(IntPtr a, IntPtr stack, ThreadBody body, IntPtr arg, uint flags, out uint id);
    [DllImport("kernel32")] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("ole32")] private static extern int OleInitialize(IntPtr reserved);

    private const uint LButtonDown = 0x201, LButtonUp = 0x202, MouseMove = 0x200, KeyDown = 0x100, KeyUp = 0x101, SysKeyDown = 0x104, Close = 0x10, Timer = 0x113;

    // ── harness ────────────────────────────────────────────────────────────────

    private sealed class Harness(MainWindow window, WorkflowRunViewModel vm, FakeDialogs dialogs)
    {
        private readonly IntPtr _hwnd = new WindowInteropHelper(window).Handle;

        public MainWindow Window { get; } = window;
        public WorkflowRunViewModel Vm { get; } = vm;
        public FakeDialogs Dialogs { get; } = dialogs;
        public bool Closed { get; set; }

        public Button Button(string content) => Find<Button>(Window, b => Equals(b.Content, content))
            ?? throw new InvalidOperationException($"no button '{content}'");

        public Button RunButton => Find<Button>(Window, b => b.IsDefault)
            ?? throw new InvalidOperationException("no Run button");

        /// <summary>Puts a click on <paramref name="button"/> into the queue, as Windows does when the user clicks.</summary>
        public void PostClick(Button button)
        {
            var source = (HwndSource)PresentationSource.FromVisual(button)!;
            var p = source.CompositionTarget!.TransformToDevice.Transform(button.TransformToAncestor(source.RootVisual)
                .Transform(new Point(button.ActualWidth / 2, button.ActualHeight / 2)));
            var at = (IntPtr)(((int)p.Y << 16) | (int)p.X);
            PostMessageW(_hwnd, MouseMove, 0, at);
            PostMessageW(_hwnd, LButtonDown, 1, at);
            PostMessageW(_hwnd, LButtonUp, 0, at);
        }

        /// <param name="repeat">Windows sets this flag when the key was already down, i.e. when it is held.</param>
        public void PostEnterDown(bool repeat = false)
            => PostMessageW(_hwnd, KeyDown, 0x0D, repeat ? 0x401C0001 : 0x001C0001);

        public void PostEnterUp() => PostMessageW(_hwnd, KeyUp, 0x0D, unchecked((IntPtr)(int)0xC01C0001));

        public void PostEnter()
        {
            PostEnterDown();
            PostEnterUp();
        }

        public void PostAltF4() => PostMessageW(_hwnd, SysKeyDown, 0x73, 0x203E0001);

        public void PostClose() => PostMessageW(_hwnd, Close, 0, 0);

        // Windows hands out what the user did only when no other message is waiting (WPF's own work arrives as posted
        // messages), and timers last. The user's input is posted here too, so that order has to be kept by hand.
        private static bool NextMessage(out Msg m)
            => PeekMessageW(out m, IntPtr.Zero, 0, Close - 1, 1)
               || PeekMessageW(out m, IntPtr.Zero, Close + 1, KeyDown - 1, 1)
               || PeekMessageW(out m, IntPtr.Zero, 0x10A, Timer - 1, 1)
               || PeekMessageW(out m, IntPtr.Zero, Timer + 1, MouseMove - 1, 1)
               || PeekMessageW(out m, IntPtr.Zero, 0x20F, 0xFFFF, 1)
               || PeekMessageW(out m, IntPtr.Zero, Close, Close, 1)
               || PeekMessageW(out m, IntPtr.Zero, KeyDown, 0x109, 1)
               || PeekMessageW(out m, IntPtr.Zero, MouseMove, 0x20E, 1)
               || PeekMessageW(out m, IntPtr.Zero, 0, 0, 1);

        /// <summary>Handles messages until <paramref name="done"/>; fails after ten seconds.</summary>
        public void PumpUntil(Func<bool> done, string what)
        {
            Pump(10_000, done);
            done().Should().BeTrue(what);
        }

        /// <summary>Handles messages for <paramref name="ms"/> milliseconds, or until <paramref name="done"/>.</summary>
        public void Pump(int ms, Func<bool>? done = null)
        {
            var end = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < end && done?.Invoke() != true)
            {
                if (!NextMessage(out var m)) { Thread.Sleep(1); continue; }
                if (m.Id is LButtonDown or LButtonUp or KeyDown or KeyUp or SysKeyDown)
                {
                    var keys = new byte[256];
                    GetKeyboardState(keys);
                    keys[m.Id is LButtonDown or LButtonUp ? 1 : (int)m.W] = (byte)(m.Id is LButtonDown or KeyDown or SysKeyDown ? 0x80 : 0);
                    keys[0x12] = (byte)(m.Id is SysKeyDown ? 0x80 : 0); // Alt
                    SetKeyboardState(keys);
                }
                var raw = new MSG { hwnd = m.Hwnd, message = (int)m.Id, wParam = m.W, lParam = m.L, time = (int)m.Time };
                if (!ComponentDispatcher.RaiseThreadMessage(ref raw)) DispatchMessageW(ref m);
            }
        }
    }

    private static T? Find<T>(DependencyObject root, Func<T, bool> wanted) where T : DependencyObject
    {
        if (root is T t && wanted(t)) return t;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (Find(VisualTreeHelper.GetChild(root, i), wanted) is { } found) return found;
        return null;
    }

    private sealed class ThrowingClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new InvalidOperationException("no clock");
    }

    private static Task<TaskResult> Ok() => Task.FromResult(new TaskResult(true, [], TimeSpan.Zero));

    /// <summary>
    /// Shows the main window on the run view of a workflow with the tasks <paramref name="tasks"/> (name → body) and
    /// lets <paramref name="body"/> use it.
    /// </summary>
    private void WithWindow(
        Action<Harness> body, Func<Harness, (string Name, Func<Task<TaskResult>> Run)[]> tasks, TimeProvider? clock = null)
    {
        Exception? failure = null;
        ThreadBody thread = _ =>
        {
            var desktop = CreateDesktopW("itrq-" + Guid.NewGuid().ToString("N"), IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
            try
            {
                if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop))
                    throw new InvalidOperationException($"no separate desktop: {Marshal.GetLastWin32Error()}");
                OleInitialize(IntPtr.Zero).Should().BeGreaterThanOrEqualTo(0);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());

                var bodies = new Dictionary<string, Func<Task<TaskResult>>>();
                var registry = Substitute.For<ITaskRegistry>();
                registry.FindTask(Arg.Any<string>()).Returns(call =>
                {
                    var run = bodies[call.Arg<string>()];
                    var task = Substitute.For<IWorkflowTask>();
                    task.ExecuteAsync(Arg.Any<TaskExecutionContext>(), Arg.Any<CancellationToken>()).Returns(_ => run());
                    return task;
                });
                var runVm = new WorkflowRunViewModel(
                    new WorkflowSessionFactory(_dir, registry, NullLogger<WorkflowSession>.Instance, clock), new UiLogSink(null));
                var loader = Substitute.For<IWorkflowLoader>();
                loader.LoadAll().Returns(new WorkflowLoadResult([], []));
                var shell = new ShellViewModel(new WorkflowListViewModel(loader), runVm);
                var dialogs = new FakeDialogs();
                // At a fixed place: WPF ignores mouse messages for a part of the window that is off the desktop.
                var window = new MainWindow(shell, dialogs: dialogs) { Left = 0, Top = 0 };
                window.Show();
                var harness = new Harness(window, runVm, dialogs);
                window.Closed += (_, _) => harness.Closed = true;

                foreach (var (name, run) in tasks(harness)) bodies[name] = run;
                runVm.InitializeFor(new WorkflowDefinition("wf", "Workflow", null, [.. bodies.Keys.Select(t =>
                    new TaskNode(t, t, new Dictionary<string, TaskOutputRef>(), new Dictionary<string, string> { ["o"] = t }))]));
                shell.CurrentViewModel = runVm;
                harness.Pump(300);

                body(harness);

                dialogs.ConfirmAnswer = true;
                if (!harness.Closed) window.Close();
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                if (desktop != IntPtr.Zero) CloseDesktop(desktop);
            }
            return 0;
        };
        var handle = CreateThread(IntPtr.Zero, IntPtr.Zero, thread, IntPtr.Zero, 0, out var _);
        WaitForSingleObject(handle, 60_000).Should().Be(0);
        CloseHandle(handle);
        GC.KeepAlive(thread);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    // ── clicks and keys during a task ──────────────────────────────────────────

    [Theory]
    [InlineData("mouse", false)]
    [InlineData("enter", false)]
    [InlineData("mouse", true)]
    [InlineData("enter", true)]
    public void InputWhileATaskBlocksTheWindow_DoesNotStartTheNextTask(string input, bool endsWithFileWrite)
    {
        var started = new List<string>();
        void Input(Harness h) { if (input == "mouse") h.PostClick(h.RunButton); else h.PostEnter(); }

        WithWindow(h =>
        {
            Input(h);
            h.Pump(900);
            started.Should().Equal(["First"], "the user has not seen the first result yet");
            h.Vm.Tasks[0].Status.Should().Be(TaskRowStatus.Completed);
            h.PumpUntil(() => h.RunButton.IsEnabled, "Run is available again once the result is shown");

            Input(h);
            h.PumpUntil(() => started.Count == 2, "a new click starts the next task");
        },
        h =>
        [
            ("First", async () =>
            {
                started.Add("First");
                Input(h);
                Thread.Sleep(600); // the synchronous part (workbook reading); longer than the lock after a click
                Input(h);
                if (endsWithFileWrite) await File.WriteAllTextAsync(Path.Combine(_dir, "report.json"), new string('x', 50_000));
                return await Ok();
            }),
            ("Second", () => { started.Add("Second"); return Ok(); }),
        ]);
    }

    // A task that copies a small file is finished before the second click of a double click arrives.
    [Theory]
    [InlineData("mouse")]
    [InlineData("enter")]
    public void SecondClickRightAfterAVeryFastTask_DoesNotStartTheNextTask(string input)
    {
        var started = new List<string>();
        void Input(Harness h) { if (input == "mouse") h.PostClick(h.RunButton); else h.PostEnter(); }

        WithWindow(h =>
        {
            Input(h);
            // The window accepts input again, only Run is still locked: that lock is what this test is about.
            h.PumpUntil(() => h.Vm.Tasks[0].Status == TaskRowStatus.Completed && !h.Vm.IsTaskRunning, "the task takes no time");
            Input(h);
            h.Pump(600);
            started.Should().Equal(["First"], "this was the second click of a double click");
            h.PumpUntil(() => h.RunButton.IsEnabled, "Run is available again");

            Input(h);
            h.PumpUntil(() => started.Count == 2, "a new click starts the next task");
        },
        _ => [("First", () => { started.Add("First"); return Ok(); }), ("Second", () => { started.Add("Second"); return Ok(); })]);
    }

    [Fact]
    public void EnterHeldDown_StartsOneTaskOnly()
    {
        var started = new List<string>();

        WithWindow(h =>
        {
            for (var i = 0; i < 40; i++)
            {
                h.PostEnterDown(repeat: i > 0);
                h.Pump(30);
            }
            h.PostEnterUp();
            h.Pump(50);
            started.Should().Equal("First");

            h.PostEnter();
            h.PumpUntil(() => started.Count == 2, "a new key press starts the next task");
        },
        _ => [("First", () => { started.Add("First"); return Ok(); }), ("Second", () => { started.Add("Second"); return Ok(); })]);
    }

    // The key-up went to another window, e.g. a message box that opened meanwhile. The next press is a real one.
    [Fact]
    public void EnterAfterALostKeyUp_StartsTheNextTask()
    {
        var started = new List<string>();

        WithWindow(h =>
        {
            h.PostEnterDown();
            h.PumpUntil(() => started.Count == 1 && h.RunButton.IsEnabled, "the first task is over");

            h.PostEnterDown();
            h.PumpUntil(() => started.Count == 2, "the key was released in between");
        },
        _ => [("First", () => { started.Add("First"); return Ok(); }), ("Second", () => { started.Add("Second"); return Ok(); })]);
    }

    [Fact]
    public void ButtonsAreGreyedOutWhileATaskRuns_AndBackWaitsForTheUser()
    {
        var pending = new TaskCompletionSource<TaskResult>();
        var backs = 0;

        WithWindow(h =>
        {
            h.Vm.BackRequested += () => backs++;
            Button[] buttons = [h.Button("← Back"), h.Button("Open working folder"), h.RunButton];
            buttons.Should().OnlyContain(b => b.IsEnabled);

            h.PostClick(h.RunButton);
            h.PumpUntil(() => h.Vm.RunningTaskName is not null, "the task runs");
            buttons.Should().OnlyContain(b => !b.IsEnabled);
            h.PostClick(buttons[0]);
            h.Pump(50);

            pending.SetResult(new TaskResult(true, [], TimeSpan.Zero));
            h.PumpUntil(() => buttons.All(b => b.IsEnabled), "the task is over");
            backs.Should().Be(0);

            h.PostClick(buttons[0]);
            h.Pump(100);
            backs.Should().Be(1);
        },
        _ => [("First", () => pending.Task), ("Second", Ok)]);
    }

    // ── closing the window during a task ───────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingWhileATaskRuns_AsksFirst(bool answer)
    {
        var pending = new TaskCompletionSource<TaskResult>();

        WithWindow(h =>
        {
            h.Dialogs.ConfirmAnswer = answer;
            h.PostClick(h.RunButton);
            h.PumpUntil(() => h.Vm.RunningTaskName is not null, "the task runs");

            h.PostClose();
            h.PumpUntil(() => h.Dialogs.Confirms.Count > 0, "the user is asked");

            h.Closed.Should().Be(answer);
            h.Dialogs.Confirms.Should().ContainSingle().Which.Should().Contain("Slow copy");
            h.Dialogs.LastDefaultYes.Should().BeFalse("Enter must not close the window by accident");
            if (answer) return;

            pending.SetResult(new TaskResult(true, [], TimeSpan.Zero));
            h.PumpUntil(() => h.Vm.Tasks[0].Status == TaskRowStatus.Completed && !h.Vm.IsTaskRunning, "the task went on");
            h.PostClose();
            h.PumpUntil(() => h.Closed, "nothing runs any more");
            h.Dialogs.Confirms.Should().ContainSingle("no task is running any more");
        },
        _ => [("Slow copy", () => pending.Task)]);
    }

    // The click waited while the window was frozen: closing now would hide the result. A task that ends with a file
    // write hands the click over while it is, for a moment, still running.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CloseClickedWhileATaskBlocksTheWindow_IsDiscarded(bool endsWithFileWrite)
    {
        WithWindow(h =>
        {
            h.PostClick(h.RunButton);
            h.PumpUntil(() => h.Vm.Tasks[0].Status == TaskRowStatus.Completed && !h.Vm.IsTaskRunning, "the task ends");
            h.Pump(100);
            h.Closed.Should().BeFalse();
            h.Dialogs.Confirms.Should().BeEmpty("the task is over, there is nothing to ask");
            h.Vm.Tasks[0].Status.Should().Be(TaskRowStatus.Completed);

            h.PostClose();
            h.Pump(100);
            h.Closed.Should().BeTrue();
        },
        h => [("First", async () =>
        {
            h.PostClose();
            Thread.Sleep(700);
            if (endsWithFileWrite) await Task.Delay(100);
            return await Ok();
        })]);
    }

    [Fact]
    public void AltF4WhileATaskRuns_AsksLikeTheCloseButton()
    {
        var pending = new TaskCompletionSource<TaskResult>();

        WithWindow(h =>
        {
            h.Dialogs.ConfirmAnswer = false;
            h.PostClick(h.RunButton);
            h.PumpUntil(() => h.Vm.RunningTaskName is not null, "the task runs");

            h.PostAltF4();
            h.PumpUntil(() => h.Dialogs.Confirms.Count > 0, "the user is asked");
            h.Closed.Should().BeFalse();
            pending.SetResult(new TaskResult(true, [], TimeSpan.Zero));
        },
        _ => [("Slow copy", () => pending.Task)]);
    }

    // The session can be continued after a cancelled task, so the window must let the user do it.
    [Fact]
    public void TaskThatCancelsItself_CanBeRunAgain()
    {
        var runs = 0;

        WithWindow(h =>
        {
            Dispatcher.CurrentDispatcher.UnhandledException += (_, e) => e.Handled = true;
            h.PostClick(h.RunButton);
            h.PumpUntil(() => runs == 1 && h.RunButton.IsEnabled, "Run is available again");
            h.Vm.RunButtonLabel.Should().Be("Run next task", "the first task is done");

            h.PostClick(h.RunButton);
            h.PumpUntil(() => runs == 2 && h.RunButton.IsEnabled, "Run is available again");
            h.Vm.RunButtonLabel.Should().Be("Run next task", "the second task has not run yet");
            h.Vm.Tasks[1].Status.Should().Be(TaskRowStatus.Ready);

            h.PostClick(h.RunButton);
            h.PumpUntil(() => h.Vm.Tasks[1].Status == TaskRowStatus.Completed, "it runs this time");
        },
        _ =>
        [
            ("First", () => { runs++; return Ok(); }),
            ("Second", () => ++runs == 2 ? throw new OperationCanceledException() : Ok()),
        ]);
    }

    // An error outside the task itself must not leave the window locked.
    [Fact]
    public void UnexpectedErrorInTheRun_BackAndClosingWorkAgain()
    {
        WithWindow(h =>
        {
            Exception? shown = null;
            Dispatcher.CurrentDispatcher.UnhandledException += (_, e) => { shown = e.Exception; e.Handled = true; };

            h.PostClick(h.RunButton);
            h.PumpUntil(() => shown is not null, "the error is reported");

            shown.Should().BeOfType<InvalidOperationException>().Which.Message.Should().Be("no clock");
            h.Vm.Tasks[0].Status.Should().Be(TaskRowStatus.Failed);
            h.Vm.RunButtonLabel.Should().Be("Workflow failed");
            h.RunButton.IsEnabled.Should().BeFalse();
            h.Button("← Back").IsEnabled.Should().BeTrue();
            h.PostClose();
            h.Pump(100);
            h.Closed.Should().BeTrue();
            h.Dialogs.Confirms.Should().BeEmpty();
        },
        _ => [("First", Ok)], new ThrowingClock());
    }
}
