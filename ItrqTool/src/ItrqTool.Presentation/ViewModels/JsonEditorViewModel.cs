using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItrqTool.Application.Editing;
using ItrqTool.Domain;
using ItrqTool.Presentation.Services;

namespace ItrqTool.Presentation.ViewModels;

/// <summary>
/// The JSON editor window: one tab per file (full path, OrdinalIgnoreCase). Opening an open file selects its
/// tab. Closing a tab or the window asks about unsaved changes.
/// </summary>
public partial class JsonEditorViewModel : ObservableObject, IJsonEditorHost
{
    private readonly IEditableTextFileStore _store;
    private readonly IWorkflowLoader _loader;
    private readonly IFileDialogService _dialogs;
    private readonly string _baseDirectory;
    private readonly Func<ICheckScheduler> _schedulerFactory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WindowTitle))]
    private JsonEditorTabViewModel? _selectedTab;

    public JsonEditorViewModel(
        IEditableTextFileStore store,
        IWorkflowLoader loader,
        IFileDialogService dialogs,
        string baseDirectory,
        Func<ICheckScheduler>? schedulerFactory = null)
    {
        _store = store;
        _loader = loader;
        _dialogs = dialogs;
        _baseDirectory = baseDirectory;
        _schedulerFactory = schedulerFactory ?? (() => new ImmediateCheckScheduler());
    }

    /// <summary>The open tabs, in the order they were opened.</summary>
    public ObservableCollection<JsonEditorTabViewModel> Tabs { get; } = [];

    /// <summary>The window title.</summary>
    public string WindowTitle => SelectedTab is null ? "JSON editor" : "JSON editor — " + SelectedTab.FileName;

    /// <summary>Raised with the full path after a file was saved.</summary>
    public event Action<string>? FileSaved;

    /// <summary>Opens <paramref name="fullPath"/> in a tab (or selects its tab); null when it could not be read.</summary>
    public JsonEditorTabViewModel? Open(string fullPath, EditorFileRole role, string? parameterName)
    {
        var path = Path.GetFullPath(fullPath);
        var existing = Tabs.FirstOrDefault(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            SelectedTab = existing;
            return existing;
        }

        var read = _store.Read(path);
        if (read.File is null)
        {
            _dialogs.ShowMessage("Open file", read.Problem ?? $"The file '{path}' could not be read.");
            return null;
        }

        var tab = new JsonEditorTabViewModel(
            this, _store, _loader, _dialogs, _schedulerFactory(), _baseDirectory,
            path, role, parameterName, read.File);
        Tabs.Add(tab);
        SelectedTab = tab;
        return tab;
    }

    /// <summary>True when <paramref name="fullPath"/> is open in a tab (full path, case-insensitive).</summary>
    public bool IsOpen(string fullPath)
    {
        var path = Path.GetFullPath(fullPath);
        return Tabs.Any(t => string.Equals(t.FilePath, path, StringComparison.OrdinalIgnoreCase));
    }

    void IJsonEditorHost.OpenFile(string fullPath, EditorFileRole role, string? parameterName)
        => Open(fullPath, role, parameterName);

    void IJsonEditorHost.NotifySaved(string fullPath)
    {
        OnPropertyChanged(nameof(WindowTitle)); // Save as changes the file name
        FileSaved?.Invoke(fullPath);
    }

    /// <summary>Closes <paramref name="tab"/>; asks Save / Discard / Cancel when it has unsaved changes.</summary>
    public bool RequestClose(JsonEditorTabViewModel tab)
    {
        if (tab.IsDirty)
        {
            SelectedTab = tab;
            var choice = _dialogs.AskSaveDiscardCancel("Unsaved changes", $"Save the changes to {tab.FileName}?");
            if (choice == SaveChoice.Cancel) return false;
            if (choice == SaveChoice.Save && !tab.TrySave()) return false;
        }

        var index = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        if (ReferenceEquals(SelectedTab, tab))
            SelectedTab = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
        return true;
    }

    /// <summary>Closes every tab, asking about each unsaved one; false when the user cancelled.</summary>
    public bool TryCloseAll()
    {
        var dirty = Tabs.Where(t => t.IsDirty).ToList();
        var toDiscard = new List<JsonEditorTabViewModel>();
        var toSave = new List<JsonEditorTabViewModel>();
        foreach (var tab in dirty)
        {
            SelectedTab = tab;
            var choice = _dialogs.AskSaveDiscardCancel("Unsaved changes", $"Save the changes to {tab.FileName}?");
            if (choice == SaveChoice.Cancel) return false;
            (choice == SaveChoice.Save ? toSave : toDiscard).Add(tab);
        }

        // Only now act: a failed save or a blocked save counts as cancel.
        foreach (var tab in toSave)
        {
            if (!tab.TrySave()) return false;
        }

        foreach (var tab in Tabs.ToList())
        {
            Tabs.Remove(tab);
        }

        SelectedTab = null;
        return true;
    }

    [RelayCommand]
    private void CloseSelectedTab()
    {
        if (SelectedTab is not null) RequestClose(SelectedTab);
    }
}
