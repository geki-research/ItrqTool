using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace ItrqTool.Presentation.Services;

/// <summary><see cref="IFileDialogService"/> with the Win32 dialogs and message boxes.</summary>
public sealed class FileDialogService : IFileDialogService
{
    /// <inheritdoc />
    public string? PickFile(string initialDirectory, string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title, CheckFileExists = false, Multiselect = false,
            RestoreDirectory = true,   // else the chosen folder becomes the working directory and can't be deleted or renamed
        };
        if (Directory.Exists(initialDirectory))
            dialog.InitialDirectory = initialDirectory;
        return ShowDialog(dialog) == true ? dialog.FileName : null;
    }

    /// <inheritdoc />
    public string? PickSaveFile(string initialDirectory, string fileName, string title)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            FileName = fileName,
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*",
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
            RestoreDirectory = true,
        };
        if (Directory.Exists(initialDirectory))
            dialog.InitialDirectory = initialDirectory;
        return ShowDialog(dialog) == true ? dialog.FileName : null;
    }

    /// <inheritdoc />
    public string? PickFolder(string initialDirectory, string title)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        if (Directory.Exists(initialDirectory))
            dialog.InitialDirectory = initialDirectory;
        return ShowDialog(dialog) == true ? dialog.FolderName : null;
    }

    /// <inheritdoc />
    public bool Confirm(string title, string message, bool defaultYes = true)
        => Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question,
               defaultYes ? MessageBoxResult.Yes : MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <inheritdoc />
    public SaveChoice AskSaveDiscardCancel(string title, string message)
        => Show(message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => SaveChoice.Save,
            MessageBoxResult.No => SaveChoice.Discard,
            _ => SaveChoice.Cancel,
        };

    /// <inheritdoc />
    public void ShowMessage(string title, string message)
        => Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    /// <inheritdoc />
    public void RevealInExplorer(string path)
    {
        try
        {
            var arguments = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\"";
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = arguments, UseShellExecute = false });
        }
        catch (Exception ex)
        {
            ShowMessage("Show in Explorer", $"Explorer could not be started: {ex.Message}");
        }
    }

    private static bool? ShowDialog(Microsoft.Win32.CommonDialog dialog)
    {
        var owner = Owner();
        return owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
    }

    private static MessageBoxResult Show(
        string message, string title, MessageBoxButton buttons, MessageBoxImage image,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var owner = Owner();
        return owner is null
            ? MessageBox.Show(message, title, buttons, image, defaultResult)
            : MessageBox.Show(owner, message, title, buttons, image, defaultResult);
    }

    private static Window? Owner()
        => System.Windows.Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
           ?? System.Windows.Application.Current?.MainWindow;
}
