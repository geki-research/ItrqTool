---
paths:
  - "workflows/**"
  - "src/ItrqTool.Application/**"
  - "src/ItrqTool.Infrastructure/JsonWorkflowLoader.cs"
  - "src/ItrqTool.Domain/Workflow*.cs"
  - "src/ItrqTool.Domain/TaskNode.cs"
  - "src/ItrqTool.Domain/TaskOutputRef.cs"
  - "src/ItrqTool.Domain/IWorkflowLoader.cs"
  - "src/ItrqTool.Domain/OutputNamePlaceholders.cs"
  - "src/ItrqTool.Tasks/Tasks/*File*Task.cs"
  - "tests/ItrqTool.Application.Tests/**"
  - "tests/ItrqTool.Domain.Tests/WorkflowGraphTests.cs"
  - "tests/ItrqTool.Domain.Tests/OutputNamePlaceholdersTests.cs"
  - "tests/ItrqTool.Infrastructure.Tests/JsonWorkflowLoaderTests.cs"
  - "tests/ItrqTool.Tasks.Tests/*File*Tests.cs"
  - "tests/ItrqTool.Tasks.Tests/TasksPlaceholderTests.cs"
  - "tests/ItrqTool.Integration.Tests/FileSources/**"
---

# Workflow files and their execution: the workflow JSON format, output-name placeholders and WorkflowSession.

Moved from CLAUDE.md; loads when Claude reads or edits a matching file. The hard constraints in CLAUDE.md (non-negotiable rules, input posture, VCP) apply here too.

## Workflow definition format (JSON)

Files live in `/workflows/*.json`. The loader reads all files in that directory at startup. A file that isn't saved as
UTF-8 is a load failure (`JsonTextFile`, see "JSON files" in `.claude/rules/tasks.md`); its working folder still counts in
the check for folders inside another one's. A field the loader doesn't know, in the workflow or in a task, is a load failure
that names it (user decision 2026-12-30: a misspelt `paramters` would drop the whole block); so there is no comment field.

```json
{
  "hierarchicalPath": "ITRQ RefYear 2025:Stage 0",
  "name": "RLQ v02 Validation",
  "tasks": [
    { "id": "load-current", "type": "StaticFileSource", "inputs": {},
      "outputs": { "output": "current.xlsx" },
      "parameters": { "sourcePath": "trial-workbooks/rlq-v02/current.xlsx" } },
    { "id": "validate", "type": "RiskLevelQuestionValidation_v02",
      "inputs": { "currentResponse": "load-current.output", "…": "…" },
      "outputs": { "report": "rlq-v02-validation-report.json" },
      "parameters": { "currentStructureFullFilename": "configs/rlq-v02.json",
        "previousStructureFullFilename": "configs/rlq-v02.json",
        "deviationThreshold": "0.25", "materialChangeExplanationTriggers": "Yes" } }
  ]
}
```

`inputs`/`outputs` are required (may be `{}`); `parameters` is optional, string-valued, and
case-insensitively keyed (two names that differ only in case, a `null` task, input or output, and a repeated task id are load
failures that name the task). Output values are plain file names placed in the working directory (rules below). Relative
structure-file and config paths, `StaticFileSource.sourcePath` and
`SelectFileFromFolderSource.sourceFolder` resolve against `AppContext.BaseDirectory`; diff-task workbook paths
are used verbatim.

**Output-name placeholders** (`OutputNamePlaceholders`, checked by `WorkflowGraph` at load time):
`[[runTimestamp]]` and `[[taskId.outputKey:fileNameInclExt|fileNameExclExt]]` (an ancestor's output) are filled
in by the session; `[[fileNameInclExt]]`/`[[fileNameExclExt]]` by a task that picks its own file. File tasks,
placeholders and the sink's `destinationFileName` placeholders: `file-tasks` skill.

**Output names** (`WorkflowGraph.ValidateOutputNames`, so the loader, the editor's live check and the `WorkflowSession`
constructor all apply it): each is a plain Windows file name (`FileNameRule`; a placeholder counts as ordinary text), and
no two outputs of a workflow have the same fixed name, ignoring case. Names known only during the run are compared by the
session and, for a name the task picks itself, by the task: `file-tasks` skill. No task replaces another one's file.

**Input reference syntax:** `"taskId.outputKey"` — the loader splits on the first `.`.
A task with no inputs declares `"inputs": {}`.
Circular references and missing upstream keys are detected at load time (`WorkflowGraph` throws
`WorkflowDefinitionException`); `JsonWorkflowLoader` records the file as a `WorkflowLoadFailure`.

**Workflow identity (`hierarchicalPath` + `name`, both required):**
The legacy top-level `"id"` field is rejected with a rename message. `hierarchicalPath` may contain
`:` separators (e.g. `"ITRQ RefYear 2025:Stage 0"`); every path segment and the `name` must be a
filesystem-legal Windows folder name (no `<>:"/\|?*` or control chars, no trailing `.`/space, no
reserved device name). Identity = (`hierarchicalPath`, `name`): `IdentitySegments` = path segments +
`name`, `IdentityKey` joins them with `/`; a resolved working-directory path over 199 chars (259 minus a 60-char
budget for output file names) is a load failure. Two checks compare files with each other, so only `LoadAll` makes them,
not `Check`: a duplicate identity (ignoring case, because Windows folder names do; the later file fails), and a workflow
whose working folder contains another one's (path `A`, name `B` beside path `A:B`, name `C`): the first task of a run
empties the folder including subfolders, so the **outer** workflow is not loaded; the inner ones are. An inner file with
an error of its own counts too, unless it is no valid JSON or its path or name is missing.

**Grouping:** an explicit `"group"` field wins; otherwise a `hierarchicalPath` containing `:` becomes the group
hierarchy in the list, and one without `:` appears under "Ungrouped". The leaf label is `name`. Exact rules:
`presentation-conventions` skill.

## Execution model — WorkflowSession

`WorkflowSession` lives in `ItrqTool.Application`. It manages all state for a single
workflow run. The user advances manually — there is no automatic execution loop.

```
WorkflowSessionStatus values:
  ReadyToRun      → a task is queued; the Run button is enabled
  Running         → current task is executing; the Run button is disabled
  AwaitingReview  → last task completed; user is reading results before advancing
  Completed       → all tasks finished successfully
  Failed          → a task returned Succeeded = false; no further advancement possible
```

**Task order** (`WorkflowGraph.GetTopologicalOrder`, used by the session and the task list): a task runs after
every task whose output it uses; among the tasks that are ready, the one listed first in the file runs next. A
file whose order respects its `inputs` therefore runs exactly as written. An effect outside `inputs` (a sink
filling a folder that a later source reads) is not a dependency: file order alone keeps those two apart.

**Execution sequence (per task):**
1. Resolve `InputPaths` from the completed tasks' recorded `OutputPaths`.
2. Resolve `OutputPaths` into the workflow's working directory (`<workflowDataRoot>/<IdentitySegments…>`),
   filling in session output-name placeholders (`file-tasks` skill). A name an earlier task's file has → `Failed`
   before the task runs. The files so far go to the task as `TaskExecutionContext.TakenOutputPaths`.
3. Call `task.ExecuteAsync(context, ct)`.
4. If `result.Succeeded` is false → set status to `Failed`, stop.
5. Record the result; a reported `ProducedOutputPaths` entry replaces that output's recorded path for downstream
   inputs (declared key, a file directly in the working directory, not an earlier task's file, else `Failed` with an
   Error). Advance
   `CurrentIndex`. Set status to `AwaitingReview` or `Completed`.

Each workflow has a dedicated, persistent working directory at
`<workflowDataRoot>/<path segment>/…/<name>` (one folder per `IdentitySegments` entry). `workflowDataRoot` comes from
appsettings.json `ItrqTool:WorkflowDataRoot` (env vars expanded; default `%USERPROFILE%\Documents\ItrqTool`).
`WorkflowSessionFactory.Create` computes the directory; `WorkflowSession`
exposes it via the `WorkingDirectory` property. The directory is
NOT created in the factory.

Files persist between tasks within a session. The first task execution of a fresh session wipes the
directory's contents first (stale files never bleed into a new run); later executions do NOT wipe. The
app never cleans working directories on close or startup — users collect deliverables when they choose.

If the wipe fails (e.g. a file locked by Excel), the session returns one `Error` message and stays at
`ReadyToRun`; the "first execution" flag flips only on a successful wipe, so the user can close
Excel and click Run again.

### Adding a new workflow
1. Create `{name}.json` in `/workflows/`.
2. All referenced `"type"` values must match existing task `TaskType` strings.
3. Verify the JSON loads without error by running the application.
4. No code changes required.
