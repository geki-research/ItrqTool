---
name: file-tasks
description: The file tasks and output-name placeholders of ItrqTool. StaticFileSource (copy one fixed file into the working folder), SelectFileFromFolderSource (pick one file from a folder by extension, ordinal ignore-case name order, sortOrder ascending/descending and 1-based rank; skips ~$ Excel owner and hidden/system files), StaticFileSink (copy a working-folder file to a destination folder). The output-name placeholder grammar in OutputNamePlaceholders (Domain): session placeholders [[runTimestamp]] and [[taskId.outputKey:fileNameInclExt|fileNameExclExt]] filled in by WorkflowSession before a task runs, task placeholders [[fileNameInclExt]] / [[fileNameExclExt]] filled in by a task that picks its own file and reported via TaskResult.ProducedOutputPaths; the load-time check in WorkflowGraph (ancestor rule), the session's run-time checks (path length, unfilled task placeholder, produced-path validation), the sink's destinationFileName placeholders ([[fileNameInclExt]], [[fileNameExclExt]], [[lastModifiedTimestamp]]; [[timestamp]] renamed), and the named-checklist trial workflow. Load when working on any file source or sink, on output file names or placeholders, on ProducedOutputPaths, or on naming a checklist or report after an input workbook.
---

# File tasks and output-name placeholders

## The three file tasks (`src/ItrqTool.Tasks/Tasks/`)

| TaskType | Inputs → outputs | Parameters |
|---|---|---|
| `StaticFileSource` | — → `output` | `sourcePath` (absolute, or relative to `AppContext.BaseDirectory`) |
| `SelectFileFromFolderSource` | — → `output` | `sourceFolder` (abs. or rel. to BaseDirectory), `extension` (`xlsx` / `.xlsx`, ci), `sortOrder` (`ascending` \| `descending`), optional `rank` (1-based, default 1) |
| `StaticFileSink` | `input` → — | `destinationFolder` (abs. or rel. to BaseDirectory; created), `destinationFileName` |

All three copy bytes (async `FileStream`); none checks content. The sink copies to `~….tmp` in the destination folder and
then replaces the destination, so a copy that fails midway leaves the delivered file as it was. If the destination is open or write-protected, the Error says so. `SelectFileFromFolderSource` refuses a
picked name that an earlier task's file already has (`TakenOutputPaths`), before it writes; `StaticFileSink` refuses such a
destination (possible only when it points into the workflow's own working folder).

**SelectFileFromFolderSource selection:** files directly in the folder (no subfolders); extension compared
manually against `Path.GetExtension` (the Windows pattern `*.xls` would also match `.xlsx`); `~$…` Excel
owner files and Hidden/System files skipped and named in the result message; sorted
`StringComparer.OrdinalIgnoreCase` (tie-break ordinal) in `sortOrder`; the file at `rank`. No candidate,
`rank` > count (message lists the candidates in order), bad `rank` (`int.TryParse`, `NumberStyles.None`,
≥ 1; present-but-empty is an error), bad `extension` or `sortOrder` → `Succeeded:false`, nothing written.

## Output-name placeholders (`src/ItrqTool.Domain/OutputNamePlaceholders.cs`)

An `outputs` value may contain `[[name]]` placeholders (names and parts case-insensitive):

| Placeholder | Kind | Filled in by | Value |
|---|---|---|---|
| `[[runTimestamp]]` | session | `WorkflowSession`, before the task runs | local time the task starts, `yyyyMMdd-HHmmss` (`RunTimestampFormat`) |
| `[[taskId.outputKey:fileNameInclExt]]` / `…:fileNameExclExt]]` | session | `WorkflowSession` | file name (with / without extension) of that upstream output's **recorded** path — a reported `ProducedOutputPaths` path included |
| `[[fileNameInclExt]]` / `[[fileNameExclExt]]` | task | a task that picks its own file (`SelectFileFromFolderSource`, via `FillTaskFileName`) | the picked file's name |

The reference splits on the first `.` like input references. Example (checklist named after the response):
`"checklist": "[[load-current-response.output:fileNameExclExt]]_[[runTimestamp]].xlsx"`.

**Load time — `WorkflowGraph.ValidateOutputNamePlaceholders`** (so `JsonWorkflowLoader.LoadAll`/`Check`, the
JSON editor's live check and the `WorkflowSession` constructor all apply it): every placeholder parses
(unknown name/part, malformed reference, leftover `[[`/`]]` → `WorkflowDefinitionException`
"Task 'x' output 'k': …"); a reference names an existing task + output key of an **ancestor** (transitive
closure over `Inputs`) — only an ancestor is sure to have run. Then `ValidateOutputNames`: every name is a plain file name
(`OutputNamePlaceholders.DescribeInvalidFileName`, placeholders replaced by ordinary text first), and no two outputs of the
workflow have the same fixed name (ignoring case). Two equal names WITH a placeholder are accepted here.

**Run time — `WorkflowSession.RunCurrentTaskAsync`:**
1. `OutputNamePlaceholders.Resolve` fills the session kinds with the run time from the injected
   `TimeProvider` (optional ctor parameter of `WorkflowSession` / `WorkflowSessionFactory`, default
   `TimeProvider.System`) and `_recordedOutputPaths`. `Failed` before the task runs: a resolved name that is no plain
   file name, one that an earlier task's file or another output of this task has (`DescribeClash` names both tasks and the
   file), or a full path over 259 chars.
2. After a successful result: `ProducedOutputPaths` entries must name a declared key and a file directly in
   the working directory, and must not be the file of an earlier task or of another output (else `Failed`; the file is
   already written then, so a task that picks a name checks `TakenOutputPaths` first); a declared output whose name still holds a task placeholder and
   that the task did not report → `Failed` ("Task 'x' does not fill in [[fileNameInclExt]] in output 'k'").
   Valid produced paths replace the recorded paths for downstream inputs and references.

## StaticFileSink `destinationFileName` placeholders

Its own (one input, so no reference): `[[fileNameInclExt]]` / `[[fileNameExclExt]]` → the input file's
name; `[[lastModifiedTimestamp]]` → the input's local last-write time `yyyyMMdd-HHmmss` (last-write, not
creation: NTFS tunneling). The former `[[timestamp]]` fails with "was renamed to [[lastModifiedTimestamp]]";
other unknown or malformed placeholders fail; nothing is placed. Typical delivery:
`"destinationFileName": "[[fileNameInclExt]]"` after an assembler that named the checklist.

## Trials and tests

- `workflows/rlq-v02-named-checklist-trial.json`: SelectFileFromFolderSource (newest of two responses,
  `[[fileNameInclExt]]`) + StaticFileSource ×2 → `RiskLevelQuestionValidation_v02` → assembler
  (`[[load-current-response.output:fileNameExclExt]]_[[runTimestamp]].xlsx`) → StaticFileSink
  (`checklist-output/rlq-v02-named`, `[[fileNameInclExt]]`). Run by
  `Integration.Tests/FileSources/NamedChecklistTrialEndToEndTests` (stages the RLQ v02 baseline workbooks
  under BaseDirectory). The other trial workflows keep fixed checklist names on purpose.
- Unit tests: `Domain.Tests/OutputNamePlaceholdersTests`, `WorkflowGraphTests` (placeholder section),
  `Application.Tests/WorkflowSessionTests` (produced paths; placeholders with a fixed `TimeProvider`),
  `Tasks.Tests/{StaticFileSource,SelectFileFromFolderSource,StaticFileSink}TaskTests`;
  `Integration.Tests/FileSources/SelectFileFromFolderSourceEndToEndTests`.
