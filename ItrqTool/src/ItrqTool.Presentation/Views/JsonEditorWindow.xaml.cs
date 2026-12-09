using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Presentation.Views;

/// <summary>
/// The non-modal JSON editor window. It builds one TabItem per tab view model in code and keeps each tab's own
/// <see cref="JsonEditorTabView"/> instance, so undo history, caret and scroll position survive tab switches. Closing the
/// window hides it once its tabs are closed; the application closes it for good through <see cref="ForceClose"/>.
/// </summary>
public partial class JsonEditorWindow : Window
{
    private readonly JsonEditorViewModel _viewModel;
    private readonly Dictionary<JsonEditorTabViewModel, TabItem> _items = new();
    private bool _force;

    public JsonEditorWindow(JsonEditorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        foreach (var tab in viewModel.Tabs) AddItem(tab);
        viewModel.Tabs.CollectionChanged += OnTabsChanged;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        TabHost.SelectionChanged += OnTabSelectionChanged;
        SyncSelection();
    }

    /// <summary>Closes the window for good (no prompt; the caller has already asked).</summary>
    public void ForceClose()
    {
        _force = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_force) return;

        e.Cancel = true;
        if (_viewModel.TryCloseAll()) Hide();
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (JsonEditorTabViewModel tab in e.OldItems)
            {
                if (_items.Remove(tab, out var item)) TabHost.Items.Remove(item);
            }
        }

        if (e.NewItems is not null)
        {
            foreach (JsonEditorTabViewModel tab in e.NewItems) AddItem(tab);
        }

        SyncSelection();
        if (_viewModel.Tabs.Count == 0 && IsVisible) Hide();
    }

    private void AddItem(JsonEditorTabViewModel tab)
    {
        var item = new TabItem
        {
            Header = tab,
            HeaderTemplate = (DataTemplate)Resources["TabHeaderTemplate"],
            Content = new JsonEditorTabView { DataContext = tab },
        };
        _items[tab] = item;
        TabHost.Items.Add(item);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(JsonEditorViewModel.SelectedTab)) SyncSelection();
    }

    private void SyncSelection()
    {
        var tab = _viewModel.SelectedTab;
        var target = tab is not null && _items.TryGetValue(tab, out var item) ? item : null;
        if (!ReferenceEquals(TabHost.SelectedItem, target)) TabHost.SelectedItem = target;
    }

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, TabHost)) return;
        var tab = (TabHost.SelectedItem as TabItem)?.Header as JsonEditorTabViewModel;
        if (!ReferenceEquals(_viewModel.SelectedTab, tab)) _viewModel.SelectedTab = tab;
    }
}
