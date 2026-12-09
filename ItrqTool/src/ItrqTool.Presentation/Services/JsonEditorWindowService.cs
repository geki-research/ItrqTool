using System.Windows;
using ItrqTool.Application.Editing;
using ItrqTool.Presentation.ViewModels;
using ItrqTool.Presentation.Views;

namespace ItrqTool.Presentation.Services;

/// <summary>
/// Owns the single non-modal editor window: creates it on first use, reuses it afterwards, and forwards
/// the saves of its tabs. The window has no owner, so it can sit beside or behind the main window.
/// </summary>
public sealed class JsonEditorWindowService(Func<JsonEditorViewModel> viewModelFactory) : IJsonEditorService
{
    private JsonEditorViewModel? _viewModel;
    private JsonEditorWindow? _window;

    /// <inheritdoc />
    public event Action<string>? FileSaved;

    /// <inheritdoc />
    public void Open(string fullPath, EditorFileRole role, string? parameterName)
    {
        if (_window is null || _viewModel is null)
        {
            _viewModel = viewModelFactory();
            _viewModel.FileSaved += path => FileSaved?.Invoke(path);
            _window = new JsonEditorWindow(_viewModel);
        }

        var tab = _viewModel.Open(fullPath, role, parameterName);
        if (tab is null && _viewModel.Tabs.Count == 0) return;

        if (!_window.IsVisible) _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <inheritdoc />
    public bool IsOpen(string fullPath) => _viewModel is not null && _viewModel.IsOpen(fullPath);

    /// <inheritdoc />
    public bool ConfirmCloseAll()
    {
        if (_window is null || _viewModel is null) return true;
        if (!_viewModel.TryCloseAll()) return false;

        _window.ForceClose();
        _window = null;
        _viewModel = null;
        return true;
    }
}
