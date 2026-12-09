using System.ComponentModel;
using System.Windows;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Presentation.Views;

public partial class MainWindow : Window
{
    private readonly IJsonEditorService? _editor;

    public MainWindow(ShellViewModel viewModel, IJsonEditorService? editor = null)
    {
        InitializeComponent();
        DataContext = viewModel;
        _editor = editor;
    }

    // Closing the application closes the JSON editor too: ask about its unsaved tabs first (Cancel keeps both open).
    protected override void OnClosing(CancelEventArgs e)
    {
        if (_editor is not null && !_editor.ConfirmCloseAll()) e.Cancel = true;
        base.OnClosing(e);
    }
}
