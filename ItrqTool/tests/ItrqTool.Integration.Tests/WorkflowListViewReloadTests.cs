using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FluentAssertions;
using NSubstitute;
using Xunit;
using ItrqTool.Domain;
using ItrqTool.Presentation.UIModels;
using ItrqTool.Presentation.ViewModels;
using ItrqTool.Presentation.Views;

namespace ItrqTool.Integration.Tests;

/// <summary>
/// The real workflow list view in a window. Selecting a group heading (or a reload of the list, which makes the tree
/// select its first node, a group) passed that node to a command typed for workflows only, which threw and ended the
/// application.
/// </summary>
public sealed class WorkflowListViewReloadTests
{
    private static void RunOnSta(Action<List<string>> body)
    {
        var unhandled = new List<string>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher.CurrentDispatcher.UnhandledException += (_, e) =>
            {
                unhandled.Add(e.Exception.ToString());
                e.Handled = true;
            };
            try { body(unhandled); }
            catch (Exception ex) { failure = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        failure.Should().BeNull();
        unhandled.Should().BeEmpty();
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static (Window Window, TreeView Tree, WorkflowListViewModel Vm) ShowList()
    {
        var loader = Substitute.For<IWorkflowLoader>();
        loader.LoadAll().Returns(_ => new WorkflowLoadResult(
            [new WorkflowDefinition("G", "One", "G", []), new WorkflowDefinition("G", "Two", "G", [])], []));
        var vm = new WorkflowListViewModel(loader);
        vm.Load();
        var view = new WorkflowListView { DataContext = vm };
        var window = new Window { Content = view, Width = 600, Height = 400, ShowActivated = false };
        window.Show();
        Pump();
        return (window, (TreeView)view.FindName("WorkflowTreeView"), vm);
    }

    private static WorkflowListItem Item(WorkflowListViewModel vm, string name)
        => vm.WorkflowGroups.SelectMany(g => g.Children).OfType<WorkflowListItem>().Single(i => i.Name == name);

    [Fact]
    public void ReloadWhileShown_WithAWorkflowSelected_DoesNotThrow_AndSelectsTheWorkflowAgain()
    {
        RunOnSta(_ =>
        {
            var (window, tree, vm) = ShowList();
            vm.SelectedWorkflow = Item(vm, "Two");
            Pump();
            tree.SelectedItem.Should().Be(Item(vm, "Two"));

            // What a save in the editor does: reload, then select by identity.
            var key = vm.SelectedWorkflow!.IdentityKey;
            vm.Load();
            vm.SelectedWorkflow = Item(vm, "Two");
            Pump();

            vm.SelectedWorkflow!.IdentityKey.Should().Be(key);
            tree.SelectedItem.Should().Be(vm.SelectedWorkflow);
            window.Close();
        });
    }

    [Fact]
    public void SelectingAGroupNode_DoesNotThrow_AndOpenIsDisabled()
    {
        RunOnSta(_ =>
        {
            var (window, tree, vm) = ShowList();
            var container = (TreeViewItem)tree.ItemContainerGenerator.ContainerFromItem(vm.WorkflowGroups[0]);

            container.IsSelected = true;
            Pump();

            vm.SelectedWorkflow.Should().BeNull();
            vm.SelectCurrentCommand.CanExecute(vm.WorkflowGroups[0]).Should().BeFalse();
            vm.SelectCurrentCommand.Execute(vm.WorkflowGroups[0]); // nothing to open, no exception
            window.Close();
        });
    }

    // Two quick clicks on the scroll arrow are a double click of the whole view.
    [Fact]
    public void DoubleClick_OpensOnlyTheWorkflowUnderTheMouse()
    {
        RunOnSta(_ =>
        {
            var loader = Substitute.For<IWorkflowLoader>();
            loader.LoadAll().Returns(_ => new WorkflowLoadResult(
                [.. Enumerable.Range(1, 40).Select(i => new WorkflowDefinition("G", $"Workflow {i:00}", "G", []))], []));
            var vm = new WorkflowListViewModel(loader);
            vm.Load();
            var opened = new List<string>();
            vm.WorkflowSelected += w => opened.Add(w.Name);
            var view = new WorkflowListView { DataContext = vm };
            var window = new Window { Content = view, Width = 600, Height = 400, ShowActivated = false, ShowInTaskbar = false };
            window.Show();
            Pump();
            vm.SelectedWorkflow = Item(vm, "Workflow 01");
            Pump();
            var tree = (TreeView)view.FindName("WorkflowTreeView");
            tree.SelectedItem.Should().Be(vm.SelectedWorkflow);

            var bar = Descendants<ScrollBar>(tree).First(b => b.Orientation == Orientation.Vertical && b.IsVisible);
            DoubleClick(Descendants<RepeatButton>(bar).First(b => b.Command == ScrollBar.LineDownCommand));
            DoubleClick(tree);
            opened.Should().BeEmpty();

            DoubleClick(Descendants<TextBlock>(tree).First(t => t.Text == "Workflow 01"));
            opened.Should().Equal("Workflow 01");

            DoubleClick(Descendants<TextBlock>(tree).First(t => t.Text == "G"));
            opened.Should().HaveCount(1, "a group only opens and closes");
            window.Close();
        });
    }

    private static void DoubleClick(UIElement element)
    {
        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.MouseDownEvent };
        typeof(MouseButtonEventArgs).GetField("_count", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(click, 2);
        click.ClickCount.Should().Be(2);
        element.RaiseEvent(click);
        Pump();
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var deeper in Descendants<T>(child)) yield return deeper;
        }
    }
}
