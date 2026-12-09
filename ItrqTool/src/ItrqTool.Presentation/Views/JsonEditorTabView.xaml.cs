using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ItrqTool.Application.Editing;
using ItrqTool.Presentation.Services;
using ItrqTool.Presentation.ViewModels;

namespace ItrqTool.Presentation.Views;

/// <summary>The text page of one editor tab. Each tab has its own instance, so undo history, caret and scroll position stay.</summary>
public partial class JsonEditorTabView : UserControl
{
    public JsonEditorTabView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is JsonEditorTabViewModel vm)
        {
            vm.AttachSurface(new TextBoxEditorSurface(Editor));
            ReportCaret();
        }
    }

    private void Editor_SelectionChanged(object sender, RoutedEventArgs e) => ReportCaret();

    private void ReportCaret()
    {
        if (DataContext is not JsonEditorTabViewModel vm) return;
        var index = Editor.CaretIndex;
        var line = Math.Max(0, Editor.GetLineIndexFromCharacterIndex(index));
        var lineStart = Editor.GetCharacterIndexFromLineIndex(line);
        vm.SetCaretPosition(line + 1, index - Math.Max(0, lineStart) + 1);
    }

    // Tab inserts two spaces; SelectedText keeps the change undoable.
    private void Editor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab && Keyboard.Modifiers == ModifierKeys.None)
        {
            Editor.SelectedText = "  ";
            Editor.CaretIndex = Editor.SelectionStart + Editor.SelectionLength;
            Editor.SelectionLength = 0;
            e.Handled = true;
        }
    }

    private sealed class TextBoxEditorSurface(TextBox box) : IEditorSurface
    {
        public (int Start, int Length) GetSelection() => (box.SelectionStart, box.SelectionLength);

        public void Apply(TextEdit edit)
        {
            box.Focus();
            box.Select(edit.Start, edit.Length);
            box.SelectedText = edit.Replacement;
            box.Select(edit.Start + edit.Replacement.Length, 0);
        }

        public void GoTo(int offset)
        {
            box.Focus();
            box.Select(Math.Clamp(offset, 0, box.Text.Length), 0);
            var line = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
            if (line >= 0) box.ScrollToLine(line);
        }
    }
}
