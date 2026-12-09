using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ItrqTool.Application.Editing;
using ItrqTool.Domain;
using ItrqTool.Presentation.Services;

namespace ItrqTool.Presentation.ViewModels;

/// <summary>What a tab asks of the editor window's view model.</summary>
public interface IJsonEditorHost
{
    /// <summary>Opens a file in another tab (or selects its tab).</summary>
    void OpenFile(string fullPath, EditorFileRole role, string? parameterName);

    /// <summary>Closes a tab (asking about unsaved changes); false when the user cancelled.</summary>
    bool RequestClose(JsonEditorTabViewModel tab);

    /// <summary>True when the file is open in a tab (full path, case-insensitive).</summary>
    bool IsOpen(string fullPath);

    /// <summary>A file was saved.</summary>
    void NotifySaved(string fullPath);
}

/// <summary>
/// One tab page of the JSON editor: the text of one file, its dirty flag, the live check (syntax, then the check for
/// the file's role) and the editing actions. Only strings, bools and ints are bindable.
/// </summary>
public partial class JsonEditorTabViewModel : ObservableObject
{
    private readonly IJsonEditorHost _host;
    private readonly IEditableTextFileStore _store;
    private readonly IWorkflowLoader _loader;
    private readonly IFileDialogService _dialogs;
    private readonly ICheckScheduler _scheduler;
    private readonly string _baseDirectory;
    private readonly EditorFileRole _role;
    private readonly string? _parameterName;
    private string _filePath;

    private IEditorSurface? _surface;
    private bool _hasBom;
    private NewLineStyle _newLine;
    private FileStamp? _stamp;
    private string _savedNormalized = string.Empty;
    private int? _problemOffset;
    private string _problemSummary = string.Empty;
    private bool _loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    private bool _isDirty;

    [ObservableProperty]
    private string _text = string.Empty;

    [ObservableProperty]
    private string _checkedAs = string.Empty;

    [ObservableProperty]
    private string _checkSummary = string.Empty;

    [ObservableProperty]
    private bool _isSyntaxError;

    [ObservableProperty]
    private bool _isCheckProblem;

    [ObservableProperty]
    private bool _canGoToProblem;

    [ObservableProperty]
    private string _caretStatus = "Ln 1, Col 1";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    /// <summary>The "checked as" label of a workflow file.</summary>
    public const string WorkflowCheckLabel = "Workflow (loader check)";

    /// <summary>The "checked as" label of any other file.</summary>
    public const string SyntaxOnlyLabel = "JSON syntax only";

    public JsonEditorTabViewModel(
        IJsonEditorHost host,
        IEditableTextFileStore store,
        IWorkflowLoader loader,
        IFileDialogService dialogs,
        ICheckScheduler scheduler,
        string baseDirectory,
        string filePath,
        EditorFileRole role,
        string? parameterName,
        EditableTextFile file)
    {
        _host = host;
        _store = store;
        _loader = loader;
        _dialogs = dialogs;
        _scheduler = scheduler;
        _baseDirectory = baseDirectory;
        _filePath = filePath;
        _role = role;
        _parameterName = parameterName;
        Load(file);
    }

    /// <summary>The full path of the file (changes after Save as).</summary>
    public string FilePath
    {
        get => _filePath;
        private set
        {
            if (SetProperty(ref _filePath, value))
            {
                OnPropertyChanged(nameof(FileName));
                OnPropertyChanged(nameof(Header));
            }
        }
    }

    /// <summary>The file name.</summary>
    public string FileName => Path.GetFileName(FilePath);

    /// <summary>The tab header: the file name, with a star when there are unsaved changes.</summary>
    public string Header => IsDirty ? FileName + "*" : FileName;

    /// <summary>Connects the tab to its text surface (called by the view).</summary>
    public void AttachSurface(IEditorSurface surface) => _surface = surface;

    /// <summary>Shows the caret position (1-based) in the status bar.</summary>
    public void SetCaretPosition(int line, int column) => CaretStatus = $"Ln {line}, Col {column}";

    partial void OnTextChanged(string value)
    {
        if (_loading) return;
        IsDirty = !string.Equals(Normalize(value), _savedNormalized, StringComparison.Ordinal);
        StatusMessage = string.Empty;
        _scheduler.Request(CheckNow);
    }

    /// <summary>
    /// Runs the live check now (the debounced check calls this): strict syntax first; then, for a workflow file, the
    /// workflow loader's own check, and for every file the duplicate-property check.
    /// </summary>
    public void CheckNow()
    {
        var text = Text;
        var syntax = JsonSyntax.Check(text);

        string? problem = null;
        string? path = null;
        int? offset = null;
        CheckedAs = _role == EditorFileRole.Workflow
            ? WorkflowCheckLabel
            : string.IsNullOrEmpty(_parameterName)
                ? SyntaxOnlyLabel
                : $"{SyntaxOnlyLabel} (opened from parameter {_parameterName})";
        if (syntax is null)
        {
            if (_role == EditorFileRole.Workflow)
                problem = _loader.Check(text, FilePath);

            if (problem is null && JsonDuplicateKeys.Find(text) is { } duplicate)
            {
                problem = duplicate.Message;
                path = duplicate.Path;
                offset = duplicate.Offset;
            }
        }

        IsSyntaxError = syntax is not null;
        IsCheckProblem = syntax is null && problem is not null;
        if (syntax is not null)
        {
            _problemOffset = syntax.Offset;
            _problemSummary = "Syntax error at " + JsonSyntax.Describe(syntax);
        }
        else if (problem is not null)
        {
            _problemOffset = offset ?? (path is null ? null : LocateProblem(text, path));
            _problemSummary = path is null ? problem : path + ": " + problem;
        }
        else
        {
            _problemOffset = null;
            _problemSummary = string.Empty;
        }

        CheckSummary = IsSyntaxError || IsCheckProblem ? _problemSummary : "No problems found";
        CanGoToProblem = _problemOffset is not null;
    }

    private static int? LocateProblem(string text, string path)
    {
        for (string? current = path; current is not null; current = JsonPathLocator.Parent(current))
        {
            var offset = JsonPathLocator.Find(text, current);
            if (offset is not null) return offset;
        }

        return null;
    }

    /// <summary>Saves the file; false when nothing was written.</summary>
    public bool TrySave() => PassesSaveChecks() && WriteOwnFile();

    // A syntax error blocks saving; a failing check asks "Save anyway?".
    private bool PassesSaveChecks()
    {
        CheckNow();
        if (IsSyntaxError)
        {
            _dialogs.ShowMessage("Save blocked", $"{_problemSummary}\n\nFix the syntax error before saving.");
            return false;
        }

        return !IsCheckProblem
            || _dialogs.Confirm("Save anyway?", $"{_problemSummary}\n\nThe file does not pass the check as \"{CheckedAs}\". Save anyway?");
    }

    private bool WriteOwnFile()
    {
        var result = _store.Write(FilePath, Text, _hasBom, _newLine, _stamp, overwriteChanged: false);
        if (result.Status == TextFileWriteStatus.Changed)
        {
            if (!_dialogs.Confirm("File changed on disk",
                    $"{FileName} was changed on disk since it was opened or last saved. Overwrite it?"))
            {
                return false;
            }

            result = _store.Write(FilePath, Text, _hasBom, _newLine, _stamp, overwriteChanged: true);
        }

        if (result.Status != TextFileWriteStatus.Saved)
        {
            _dialogs.ShowMessage("Save failed", result.Problem ?? "The file could not be saved.");
            return false;
        }

        _stamp = result.Stamp;
        _savedNormalized = Normalize(Text);
        IsDirty = false;
        StatusMessage = "Saved.";
        _host.NotifySaved(FilePath);
        return true;
    }

    [RelayCommand]
    private void Save() => TrySave();

    /// <summary>
    /// Saves the text to a file the user picks, with the checks of Save. The tab then shows the new file; the
    /// file it showed before stays as it was on disk. False when nothing was written.
    /// </summary>
    public bool TrySaveAs()
    {
        if (!PassesSaveChecks()) return false;

        var picked = _dialogs.PickSaveFile(Path.GetDirectoryName(FilePath) ?? _baseDirectory, FileName, "Save as");
        if (string.IsNullOrEmpty(picked)) return false;

        var target = Path.GetFullPath(picked);
        if (string.Equals(target, FilePath, StringComparison.OrdinalIgnoreCase)) return WriteOwnFile();

        if (_host.IsOpen(target))
        {
            _dialogs.ShowMessage("Save as", $"{Path.GetFileName(target)} is open in another tab. Close that tab first.");
            return false;
        }

        // The file dialog has already asked before replacing an existing file.
        var result = File.Exists(target)
            ? _store.Write(target, Text, _hasBom, _newLine, expectedStamp: null, overwriteChanged: true)
            : _store.Create(target, Text, _hasBom, _newLine);
        if (result.Status != TextFileWriteStatus.Saved)
        {
            _dialogs.ShowMessage("Save as failed", result.Problem ?? "The file could not be saved.");
            return false;
        }

        var previous = FilePath;
        FilePath = target;
        _stamp = result.Stamp;
        _savedNormalized = Normalize(Text);
        IsDirty = false;
        StatusMessage = "Saved as " + FileName + ".";
        CheckNow();
        _host.NotifySaved(target);
        if (_role == EditorFileRole.Workflow) ReportWorkflowLoadProblems(previous, target);
        return true;
    }

    [RelayCommand]
    private void SaveAs() => TrySaveAs();

    // A copy of a workflow keeps its name and hierarchicalPath, and the loader then reports the duplicate identity for
    // one of the two files. Show what the workflow list will show, in the loader's own words.
    private void ReportWorkflowLoadProblems(string previous, string target)
    {
        var problems = _loader.LoadAll().Failures
            .Where(f => IsSamePath(f.FilePath, target) || IsSamePath(f.FilePath, previous))
            .Select(f => $"{Path.GetFileName(f.FilePath)}: {f.ErrorMessage}")
            .ToList();
        if (problems.Count == 0) return;

        _dialogs.ShowMessage("Save as",
            $"Saved as {FileName}. The workflow list reports:\n\n{string.Join("\n", problems)}\n\n" +
            "Change the name or hierarchicalPath in one of the files so that each workflow identity is unique.");
    }

    private static bool IsSamePath(string path, string fullPath)
        => string.Equals(Path.GetFullPath(path), fullPath, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    private void Revert()
    {
        if (IsDirty && !_dialogs.Confirm("Revert", $"Discard the changes to {FileName} and reload it from disk?"))
            return;

        var read = _store.Read(FilePath);
        if (read.File is null)
        {
            _dialogs.ShowMessage("Revert failed", read.Problem ?? "The file could not be read.");
            return;
        }

        Load(read.File);
        StatusMessage = "Reloaded from disk.";
    }

    [RelayCommand]
    private void Close() => _host.RequestClose(this);

    [RelayCommand]
    private void InsertFilePath() => InsertPath(folder: false);

    [RelayCommand]
    private void InsertFolderPath() => InsertPath(folder: true);

    private void InsertPath(bool folder)
    {
        if (_surface is null) return;
        StatusMessage = string.Empty;

        var picked = folder
            ? _dialogs.PickFolder(InitialDirectory(_surface.GetSelection().Start), "Insert folder path")
            : _dialogs.PickFile(InitialDirectory(_surface.GetSelection().Start), "Insert file path");
        if (string.IsNullOrEmpty(picked)) return;

        var selection = _surface.GetSelection();
        var edit = PathInsertion.Compute(Text, selection.Start, selection.Length, Path.GetFullPath(picked));
        if (edit is null)
        {
            StatusMessage = "Put the caret in a value, not a property name.";
            return;
        }

        _surface.Apply(edit);
    }

    /// <summary>The folder of the path under the caret when it exists, else the edited file's folder.</summary>
    private string InitialDirectory(int caret)
    {
        var hit = JsonStringAtCaret.Find(Text, caret);
        if (hit is { IsPropertyName: false })
        {
            var full = PathReference.TryGetFullPath(hit.Value, _baseDirectory);
            if (full is not null)
            {
                if (Directory.Exists(full)) return full;
                var parent = Path.GetDirectoryName(full);
                if (parent is not null && Directory.Exists(parent)) return parent;
            }
        }

        return Path.GetDirectoryName(FilePath) ?? _baseDirectory;
    }

    [RelayCommand]
    private void OpenReferenced()
    {
        if (_surface is null) return;
        StatusMessage = string.Empty;

        var hit = JsonStringAtCaret.Find(Text, _surface.GetSelection().Start);
        if (hit is null || hit.IsPropertyName || string.IsNullOrWhiteSpace(hit.Value))
        {
            StatusMessage = "Put the caret in a path string first.";
            return;
        }

        var full = PathReference.TryGetFullPath(hit.Value, _baseDirectory);
        if (full is null)
        {
            StatusMessage = $"Not a valid path: {hit.Value}";
        }
        else if (File.Exists(full))
        {
            if (string.Equals(Path.GetExtension(full), ".json", StringComparison.OrdinalIgnoreCase))
                _host.OpenFile(full, EditorFileRole.Config, hit.PropertyName);
            else
                _dialogs.RevealInExplorer(full);
        }
        else if (Directory.Exists(full))
        {
            _dialogs.RevealInExplorer(full);
        }
        else
        {
            StatusMessage = $"Not found: {full}";
        }
    }

    [RelayCommand]
    private void ShowInExplorer() => _dialogs.RevealInExplorer(FilePath);

    [RelayCommand]
    private void GoToProblem()
    {
        if (_problemOffset is { } offset) _surface?.GoTo(Math.Min(offset, Text.Length));
    }

    private void Load(EditableTextFile file)
    {
        _loading = true;
        try
        {
            _hasBom = file.HasBom;
            _newLine = file.NewLine;
            _stamp = file.Stamp;
            _savedNormalized = Normalize(file.Text);
            Text = ToEditorForm(file.Text);
            IsDirty = false;
        }
        finally
        {
            _loading = false;
        }

        CheckNow();
    }

    /// <summary>Line breaks as LF (for comparing texts).</summary>
    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>The form the WPF TextBox keeps: CRLF line breaks.</summary>
    private static string ToEditorForm(string text) => Normalize(text).Replace("\n", "\r\n", StringComparison.Ordinal);
}
