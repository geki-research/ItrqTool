---
paths:
  - "src/ItrqTool.Tasks/**"
  - "tests/ItrqTool.Tasks.Tests/**"
  - "tests/ItrqTool.Integration.Tests/**"
  - "src/ItrqTool.Domain/IWorkflowTask.cs"
  - "src/ItrqTool.Domain/TaskExecutionContext.cs"
  - "src/ItrqTool.Domain/TaskResult.cs"
  - "src/ItrqTool.Domain/TaskMessage.cs"
  - "src/ItrqTool.Domain/MessageSeverity.cs"
  - "schemas/**"
  - "configs/**"
---

# Task conventions: the core task contract, task families, identity checks, inject tasks, the worksheet-structure gate, the task authoring checklist, logging in tasks and Excel reading.

Moved from CLAUDE.md; loads when Claude reads or edits a matching file. The hard constraints in CLAUDE.md (non-negotiable rules, input posture, VCP) apply here too.

## Core task contract

The **core task contract** every task touches is kept inline here. Set the
`TaskType` string to exactly match the workflow JSON `"type"` (non-negotiable rule 4).

```csharp
// ── Task contract ──────────────────────────────────────────────────────────────

public interface IWorkflowTask
{
    string TaskType { get; }
    Task<TaskResult> ExecuteAsync(TaskExecutionContext context, CancellationToken ct);
}

public record TaskExecutionContext(
    string TaskId,
    IReadOnlyDictionary<string, string> InputPaths,    // logical key → resolved absolute path
    IReadOnlyDictionary<string, string> OutputPaths,   // logical key → resolved absolute path
    ILogger Logger,
    string WorkingDirectory
)
{
    public IReadOnlyDictionary<string, string> Parameters { get; init; }   // static config from workflow JSON node
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, string> TakenOutputPaths { get; init; }   // files of earlier tasks: full path → task id;
        = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);      // check before writing a name you pick yourself
}

// ── Task result ────────────────────────────────────────────────────────────────

public record TaskResult(
    bool Succeeded,
    IReadOnlyList<TaskMessage> Messages,
    TimeSpan Duration
)
{
    // Paths actually written, by output key, when a task names an output at run time
    // (task placeholder [[fileNameInclExt]]; see the file-tasks skill). Null → declared OutputPaths stand.
    public IReadOnlyDictionary<string, string>? ProducedOutputPaths { get; init; }
}

public record TaskMessage(
    MessageSeverity Severity,
    string Text,
    DateTimeOffset Timestamp
);

public enum MessageSeverity { Info, Warning, Error }
```

### Per-sheet specifics

CLQ / RLQ / GD per-sheet diff specs and the cross-sheet diff conventions are
documented in skills, loaded on demand:
`.claude/skills/{clq-diff,rlq-diff,gd-diff,diff-task-conventions}/SKILL.md`.
A prompt may name a skill explicitly to force-load it.

### Task families

Diff tasks come in two families:
- **Special-purpose, per-sheet** (`ControlLevelQuestionDiff`, `RiskLevelQuestionDiff`,
  `GeneralDataDiff`): each has its own config record, parser, and engine because the sheet
  structure and the matching it requires demand it; settings load from external configuration
  file(s) named by node parameters. CLQ/RLQ share `HtmlQuestionDiffReportWriter`; GD has its own.
- **General-purpose, parameter-driven** (`CellRangeDiff`): compares two workbooks cell-by-cell
  at the same address over configured ranges — no matching, no sections — and is reusable across
  structurally simple sheets. It has **no config file**: all settings (files, sheets, A1 `ranges`,
  `compareScope`) are inline node parameters — see the `cell-range-diff` skill.

### Identity check tasks

`ControlLevelQuestionIdentityCheck`, `RiskLevelQuestionIdentityCheck` (incl. RLQ-ED), `GeneralDataIdentityCheck`
compare this year's EMPTY template with last year's, id first, and report ids that may no longer mean the same
question (wording changed, conflict / swapped ids, new id with known wording, unusable ids; GD also answer ids).
HTML report only; separate from validation, diff and inject. CLQ/RLQ use the first CLQ/RLQ structure files
(`configs/clq-v0x.json`, `rlq-v0x.json`, `rlq-ed-v0x.json`, also read by CLQ/RLQ validation; CLQ/RLQ diff and
inject still read their legacy pairs). See the `identity-check` skill.

### Inject tasks

**Inject tasks** (previous-year response → current-year template; each version pair VCP-frozen):
`ControlLevelQuestionInject_v02_to_v01`, `RiskLevelQuestionInject_v01_to_v02`,
`RiskLevelQuestionInjectED_v01_to_v02`, `GeneralDataInject_v01_to_v02`, the parameter-driven
`CellRangeInject`, `StaticValueInject` (fixed values from a JSON values file into one or more sheets), and
`StaticValidationRuleInject` (sets and clears data-validation rules from a JSON rules file; run it before StaticValueInject). See the
`inject-tasks` skill.

### Worksheet-structure gate

Every questionnaire validation and inject task first proves each input worksheet IS the expected
version: `StructureGate.VerifyAll` → `IWorksheetStructureMediator` compares header cells against the
shipped `schemas/<q>-<vNN>.structure.json` (e.g. `rlq-ed-v01`); GD, RLQ, RLE, GCL, ISA and CLQ validation and the identity checks use the headers of their structure files (`configs/gd-vNN.json`, `configs/rlq-vNN.json`, `configs/rle-v01.json`, `configs/gcl-vNN.json`, `configs/isa-v01.json`, `configs/clq-vNN.json`, …) instead. Outcomes stay distinct: **Match**; **Mismatch** → one Fatal
`structure.unexpected-worksheet-structure` finding per workbook (validation: prepended to the report,
task still succeeds; inject: emitted as Errors, task fails, nothing written; identity check: listed in the report, comparison continues); **AssetError** (schema
missing/unparseable/unsupported `schemaFormatVersion`) → `Succeeded:false`. A new shipped version
needs its own schema file. `CellRangeInject`, `StaticValueInject`, `StaticValidationRuleInject` and the diff tasks have no gate.

## Task authoring checklist

Follow these steps exactly when adding a new task type.

**Step 1 — Create the class in `ItrqTool.Tasks`** (`Tasks/{TaskType}Task.cs`):

```csharp
public sealed class MyNewTask : IWorkflowTask
{
    // Domain interfaces (e.g. IExcelStructureReader), Tasks-internal services (e.g.
    // IWorksheetStructureMediator), ILogger<T>. Never ClosedXML/Infrastructure/Presentation types.
    public MyNewTask(/* see comment above */) { }

    public string TaskType => "MyNew";  // ← must match "type" field in JSON exactly

    public async Task<TaskResult> ExecuteAsync(TaskExecutionContext ctx, CancellationToken ct)
    {
        var messages = new List<TaskMessage>();
        var sw = Stopwatch.StartNew();
        try
        {
            // ctx.InputPaths["key"] / ctx.OutputPaths["key"] / ctx.Parameters["key"]
            // ... business logic; a business-rule failure RETURNS Succeeded:false ...
            return new TaskResult(Succeeded: true, messages, sw.Elapsed);
        }
        catch (OperationCanceledException) { throw; }   // always rethrow cancellation
        catch (Exception ex)
        {
            messages.Add(new(MessageSeverity.Error, ex.Message, DateTimeOffset.Now));
            return new TaskResult(Succeeded: false, messages, sw.Elapsed);
        }
    }
}
```

**Step 2 — Add the workflow JSON entry** in `/workflows/{workflow}.json`.
The `"type"` value must equal the `TaskType` property string. Also add the task's entry to the end-user
task library in `publish-assets/README.html` (`deployment` skill; `ReadmeTaskLibraryTests` enforces it).

**Step 3 — Write tests** in `ItrqTool.Tasks.Tests`.
At minimum: success path, failure path (bad input), cancellation respected.

**Step 4 — Verify architecture tests still pass:** `dotnet test tests/ItrqTool.Architecture.Tests`.

No manual DI registration is needed. Scrutor scans `ItrqTool.Tasks` on startup
and registers all `IWorkflowTask` implementations automatically.

### Adding a new task type
Follow the "Task authoring checklist" above. Single-class tasks live in `ItrqTool.Tasks/Tasks/`;
a task with its own config/parser/mapper lives in its family folder (e.g. `RiskLevelQuestionInjectED/`).

### Parameter paths

Node `parameters` are strings, keyed case-insensitively. Relative structure-file and config paths, `StaticFileSource.sourcePath` and
`SelectFileFromFolderSource.sourceFolder` resolve against `AppContext.BaseDirectory` (`ConfigPathResolver`); diff-task workbook paths
are used verbatim. Full rules: "Workflow definition format" in `.claude/rules/workflows.md`.

### Logging in tasks

Tasks SHOULD inject `ILogger<TTask>` and use it for diagnostic progress messages
(Information for normal steps, Warning for recoverable issues, Error for failures).
`TaskResult.Messages` SHOULD be reserved for curated outcome summaries shown in the
result panel after the task completes — typically 1–3 messages.

## Excel reading

Tasks that process xlsx files inject **`IExcelStructureReader`** from `ItrqTool.Domain`
(implemented by `ClosedXmlExcelStructureReader`). Do NOT use `IExcelReader`: its
`ClosedXmlExcelReader` implementation is an unimplemented stub (every method throws).

- `ReadRows(file, sheet)` — every row with at least one non-blank cell, cells keyed by column letter.
- `ReadCells(file, sheet, a1Ranges)` — every address in the ranges, INCLUDING blank cells and cells
  that carry only DV/CF (the blank-safe read used for DV patching and header checks).
- `ResolveDefinedNameValues` / `GetWorksheetNames` — named-range List DV vocabulary; diagnostics.
- `ReadOverlappingRuleCells(file, sheet, rows)` — the cells with two different DV rules, blank ones included.

Each `ExcelCellStructure` carries the cell text, the DV and CF rule fields, and `NativeValue` (the
locale-safe CLR value — a `double` for numbers — used for typed inject writes and numeric
comparisons; never re-stringify it into the text). Inject tasks write through
`IExcelTemplateWriter.Populate` (or `PopulateSheets` for several sheets in one save), which preserves the
template's effective cell formatting.
A missing sheet throws `ArgumentException` (the task converts it to `Succeeded:false`). A workbook that another program has
open is an `IOException` that says so; a damaged one an `InvalidOperationException` with the cause (`RobustWorkbookLoader`).

**Values are written as they are** (`Infrastructure/Excel/ExcelStyleHelper`): a time stays a time, a leading apostrophe is kept,
and an empty text leaves a blank cell.

**Never reference ClosedXML in `ItrqTool.Tasks`.** This will be caught by the architecture tests.
See the diff skills for the DV/CF capture, display, and comparison rules.

### Two data-validation rules on one cell

Excel enforces the rule that comes first in the file and ignores the other; ClosedXML would keep the last one when it
saves (INJECT-09). The user wants to know about such cells (decision 2026-12-28), but not in the feedback checklist: the
cause is the auditor's template, not the unit.

- **Writing:** every writer calls `Infrastructure/Excel/OverlappingRules.Resolve` before saving and returns the cells
  concerned (`OverlappingRule`) for the whole workbook; the task adds `Shared/OverlappingRuleMessages.OnWrite`. A new
  writer that saves a loaded workbook must do the same.
- **Reading:** the `DataValidation*` fields hold the enforced rule, `IgnoredDataValidation` the other one. Only cells
  inside the configured sections count, in every column. Validations: the task's reader is an `OverlappingRuleCollector`;
  its `ReadRows` with the layout (CLQ, RLQ, GD) or the sheet readers' `Note` (RLE, GCL, ISA) collects the cells, and it
  adds one Warning per workbook and rule pair to the messages. Diffs: `DiffSheetReader.FindOverlappingRules`, Warning in the messages and in the report. Identity checks:
  `ReadOverlappingRuleCells`, Warning in the messages.
- A test can't create two rules with ClosedXML; use `TaskProbe.AddRule` (integration tests) as the last change to the file.

### Cells hidden in a merged area

Only the first cell of a merged area can be seen and filled. The others have `IsCoveredByMerge`, and `CoveringRange` names
the area. `StaticValueInject` and `CellRangeInject` don't write a value there and warn (`Shared/HiddenCellMessages`).

## JSON files

Read every JSON file with `JsonTextFile.Read` / `ReadAsync` (Domain), never with `File.ReadAllText`: a file that isn't
UTF-8 is refused (`NotUtf8Exception`, the message names the file) instead of silently losing its umlauts (user decision
2026-12-29). Files with a UTF-16 or UTF-32 byte order mark are read. `DependencyRulesTests` checks the source for direct reads.
