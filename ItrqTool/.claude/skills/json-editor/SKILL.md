---
name: json-editor
description: The in-app JSON editor of the ItrqTool fat client (ported from LegacyAssessmentTool) — one non-modal window with one tab per workflow or configuration file, the live check (strict JSON syntax, the workflow loader's own per-file check for workflow files, the duplicate-property check for every file — config files get NO task-aware validation), Save / Save as / Revert (BOM and newline style kept, atomic write, changed-on-disk prompt), Insert file/folder path, Open referenced file (F12), Go to problem, and its entry points (workflow list "Edit workflow file" and per-load-failure "Edit", run view "Edit workflow file", saved-file banner, Parameters-tab "Edit"). Covers where each piece lives (Application/Editing helpers incl. JsonDuplicateKeys and PathReference, Domain IEditableTextFileStore / IWorkflowLoader.Check / WorkflowDefinition.SourceFilePath, Infrastructure TextFileStore, Presentation services/view models/views), lifetime and shutdown (ShutdownMode.OnMainWindowClose, ConfirmCloseAll), the list reload/reselect after a save, the Debug-build caveat, the tests and fakes, and how a task-aware config check would be added later. Load when working on the editor, its entry points, the editing helpers, TextFileStore, or IWorkflowLoader.Check.
---

# JSON editor (workflow and configuration files)

A Presentation feature, not a task: it changes no task, config, schema or workflow behaviour. Ported from
LegacyAssessmentTool (its architecture §16, rulings JE1–JE7) with one deliberate reduction: **configuration files
are checked for syntax only** (plus duplicate properties). The sibling's task-aware `IConfigurationFileCheck` was
not ported — see "Adding a task-aware config check" below.

## Where things live

| Layer | Piece | Responsibility |
|---|---|---|
| Domain | `WorkflowDefinition.SourceFilePath` (init-only), `IWorkflowLoader.Check(text, filePath)`, `IEditableTextFileStore` + records (`EditableTextFile`, `FileStamp`, `NewLineStyle`, `TextFileReadResult`, `TextFileWrite*`) | ports and data |
| Application | `Editing/JsonSyntax`, `JsonDuplicateKeys`, `JsonStringAtCaret`, `PathInsertion`, `JsonPathLocator`, `PathReference`, `TextEdit` (+ `EditorFileRole`) | pure `System.Text.Json` text helpers: strict syntax with line/column, first repeated property (path + char offset), the string literal at a caret, the path-insertion edit, JSON-path → offset, path resolution identical to `ConfigPathResolver` |
| Infrastructure | `TextFileStore`; `JsonWorkflowLoader.Check` | strict UTF-8, BOM + newline detection, temp file + `File.Replace`, change detection by stamp, Create without overwrite; `ParseFile` = file read + `ParseText` (sets `SourceFilePath`), `LoadAll` and `Check` share it |
| Presentation | `Services/EditorServices.cs` (`IEditorSurface`, `ICheckScheduler`, `ImmediateCheckScheduler`, `IJsonEditorService`), `IFileDialogService` + `FileDialogService`, `DispatcherCheckScheduler`, `JsonEditorWindowService`; `ViewModels/JsonEditorViewModel`, `JsonEditorTabViewModel`; `Views/JsonEditorWindow`, `JsonEditorTabView` | the window, one view model per tab, entry points |

Presentation never references Tasks for the editor; nothing in Tasks knows about it.

## Behaviour

- **Tabs.** One tab per file (full path, `OrdinalIgnoreCase`); opening an open file selects its tab. The window
  builds one `TabItem` + `JsonEditorTabView` (plain `TextBox`, Consolas) per tab in code-behind so undo, caret and
  scroll survive tab switches. Only strings, bools, ints and tab view models are bindable (rule 5).
- **Check** (debounced ~300 ms via `ICheckScheduler`; tests call `CheckNow()`): `JsonSyntax.Check` (RFC 8259, no
  comments/trailing commas) → for a **workflow** tab `IWorkflowLoader.Check` (same messages as a `LoadAll` failure,
  minus duplicate identity) → for **every** tab `JsonDuplicateKeys.Find` (a repeated property silently loses its
  earlier value when read; names that differ only in letter case count as repeated, because the files are read that way; not so the names of a workflow's `inputs` and `outputs`). "Checked as": `Workflow (loader check)` or `JSON syntax only` (+ "opened from parameter
  X" when opened from a run-view parameter). Status bar colours: green ok, amber check problem, red syntax error.
- **Save** (Ctrl+S): a syntax error blocks; a check problem asks "Save anyway?"; a file changed on disk since read
  or last save asks before overwriting. Writes keep BOM and CRLF/LF style. **Save as** (Ctrl+Shift+S): same checks,
  refuses a file open in another tab, the tab then follows the new file; for a workflow tab it shows any
  `LoadAll` failure for the new or old file (typically duplicate identity of a copy). **Revert** reloads from disk.
- **Insert file / folder path**: full absolute path, JSON-escaped; replaces the selection, or the string under the
  caret, else inserts a quoted string; nothing inside a property name. Dialog starts in the folder of the path
  under the caret, else the edited file's folder.
- **Open referenced file** (F12): the string under the caret, resolved like `ConfigPathResolver` (relative →
  `AppContext.BaseDirectory`); an existing `.json` opens in a tab (config role, named after the owning property),
  other files/folders are shown in Explorer, a missing target gives a status message.
- **Go to problem**: syntax error offset, or the repeated property name. Tab key inserts two spaces (undoable).

## Entry points

- **Workflow list**: "Edit workflow file" (selected workflow's `SourceFilePath`), "Edit" on each load-failure row
  (`WorkflowLoadFailureItem.FilePath`). After `FileSaved` for a known workflow/failure file or any `.json`
  directly in the workflows folder: `Load()` and reselect the previous `IdentityKey`;
  `WorkflowListView.xaml.cs` selects the matching `TreeViewItem` at `DispatcherPriority.Loaded`.
- **Run view**: header "Edit workflow file"; a banner "The workflow file was changed. Go back to the list to load
  it." when the current workflow's file is saved (the session keeps the definition it started with; cleared in
  `InitializeFor`); Parameters tab "Edit" for a value resolving to an existing `.json` (`TaskParameterItem.CanEdit`
  / `ResolvedPath`). A saved config file needs nothing: tasks read it when they run.
- **Lifetime**: `JsonEditorWindowService` (singleton) creates the window on first use (no owner) and reuses it;
  closing the window asks Save/Discard/Cancel per unsaved tab, then hides it. `App` sets
  `ShutdownMode.OnMainWindowClose`; `MainWindow.OnClosing` cancels when the user wants to wait for a running task, or `ConfirmCloseAll()` is false.

## Caveats

- **Debug builds edit the `bin/` copies.** The csproj copies `workflows/` and `configs/` next to the exe and the app
  reads `AppContext.BaseDirectory`, so in a dev build the editor changes `bin/Debug/.../workflows|configs`, not the
  repo files. Copy changes back deliberately (PreserveNewest will not overwrite a newer bin copy).
- Diff-task workbook parameters (`previousWorkbookFullFilename`, `file1Path`, …) are used verbatim by their tasks;
  Edit / Open folder resolve relative values against the exe folder, which matches every other parameter.
- The GD trial workflows reference `configs/gd-v0x-validation-trial-structure.json`, which only the integration
  tests generate, so those parameters show no Edit button in a fresh build.

## Adding a task-aware config check (not built)

`IJsonEditorService.Open(path, role, parameterName)` already carries the parameter name; the tab shows it. A real
check needs **(TaskType, parameter key)**, not the parameter name alone (`configurationFullFilename` means a
different config per task). Pattern from the sibling: a Domain port (`Check(…) → (CheckedAs, Problem, JsonPath)`)
implemented in Tasks, registered in the composition root, called by the tab after the syntax check. Known gaps
found when this was scoped: CLQ/RLQ unknown `SeverityOverrides` keys are only rejected inside
`ValidationPipeline.RunFromAlignedGated`; inject configs need their sibling validation configs on disk; GD
allowed-empty lists need the empty template; the diff and checklist configs are deserialized leniently.

## Tests

- Application: `Editing/JsonEditingHelperTests.cs`, `JsonDuplicateKeysTests.cs`, `PathReferenceTests.cs`.
- Infrastructure: `JsonEditorInfrastructureTests.cs` (`TextFileStore`; `Check` ≡ `LoadAll` messages;
  `SourceFilePath`), `TextFileStoreCreateTests.cs`.
- Integration: `JsonEditorViewModelTests.cs` (fakes `FakeSurface`, `ManualScheduler`; `FakeDialogs` in
  `TestFakes.cs`), `JsonEditorEntryPointTests.cs` (list/run entry points, DI, `PathReference` ==
  `ConfigPathResolver`, no Domain type on any view-model/UI-model bindable surface), `WorkflowListViewReloadTests.cs`.
