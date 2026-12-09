using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ItrqTool.Presentation.UIModels;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Presentation.Views;

public partial class WorkflowListView : UserControl
{
    public WorkflowListView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void WorkflowTreeView_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is not WorkflowListViewModel vm) return;
        vm.SelectedWorkflow = e.NewValue as WorkflowListItem;
    }

    // A selection made by the view model (after a reload, e.g. when the editor saved a workflow file) is shown in the tree.
    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is WorkflowListViewModel old) old.PropertyChanged -= OnViewModelPropertyChanged;
        if (e.NewValue is WorkflowListViewModel vm) vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(WorkflowListViewModel.SelectedWorkflow)) return;
        if (sender is not WorkflowListViewModel { SelectedWorkflow: { } wanted }) return;
        if (Equals(WorkflowTreeView.SelectedItem, wanted)) return;

        // The tree items of a freshly loaded list are generated later, so select once the layout has run.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (DataContext is WorkflowListViewModel { SelectedWorkflow: { } current } && Equals(current, wanted))
                SelectInTree(WorkflowTreeView, wanted);
        });
    }

    private static bool SelectInTree(ItemsControl parent, WorkflowListItem wanted)
    {
        parent.UpdateLayout();
        foreach (var item in parent.Items)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(item) is not TreeViewItem container) continue;
            if (Equals(item, wanted))
            {
                container.IsSelected = true;
                container.BringIntoView();
                return true;
            }

            if (item is WorkflowGroupItem && SelectInTree(container, wanted)) return true;
        }

        return false;
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (DataContext is not WorkflowListViewModel vm) return;
        if (WorkflowTreeView.SelectedItem is not WorkflowListItem selected) return;
        if (vm.SelectCurrentCommand.CanExecute(selected))
            vm.SelectCurrentCommand.Execute(selected);
    }
}
