---
name: gd-diff
description: General Data sheet diff task (GeneralDataDiffTask, TaskType "GeneralDataDiff"). The multi-row question model (a question spans multiple sheet rows with D/E/F answer cells and a G explanation cell), the structure-JSON format including the optional-rowspan shorthand, GeneralDataConfig / GeneralDataQuestionParser, the cell-inclusion rule, per-cell diffing (answer cells keyed by (RowOffset, Column), explanation cells by RowOffset, other cells by role), the full record family, the writer note (own writer, shared report parts), the architectural note about GD exposing a standalone parser (the "third-sibling trigger did not fire" rationale), and the parameters. Load when working on the General Data diff, its config, parser, engine, per-cell diffing, or records. See also diff-task-conventions for the shared matching/DV/CF machinery.
---

# General Data diff

The third diff task. Compares the General Data sheet between two reference years;
produces an interactive HTML report. Unlike CLQ and RLQ (one question per sheet
row), a General Data question can span multiple sheet rows with a variable number
of template-label cells across columns D/E/F per row and an explanation cell in
column G. Shared matching/DV/CF machinery is in the `diff-task-conventions` skill.

- **Default sheet name**: `"General Data"`
- **Default columns**: B=question number, C=text/section header, D/E/F=answer
  template labels, G=explanation prompt
- **Task type**: `GeneralDataDiff`
- **Namespace**: `ItrqTool.Tasks.GeneralDataDiff` (engine, records, parser,
  formatter) and `ItrqTool.Tasks` (task orchestrator `GeneralDataDiffTask`)
- **Default report title**: `"General Data Diff Report"`
- **Default output filename**: `general-data-diff.html`
- **Matching**: the shared `QuestionMatcher` on the question's first text cell.
- **Per-cell diffing** (novel vs CLQ/RLQ): answer cells keyed by
  `(RowOffset, Column)`; explanation cells keyed by `RowOffset`; `OtherCells` (number and question text of the
  further rows, additional columns of every row) keyed by role and `RowOffset`. A
  `ChangedQuestion` may have `AnswerCellsChanged = true` and/or
  `ExplanationCellsChanged = true` and/or `OtherCellChanges` independently of
  `TextChanged` and `NumberChanged`. Answer cells are paired by column **letter**: if an
  answer column moves, its cells show up as gone and new.

## Writer

`HtmlGeneralDataDiffReportWriter` (in `ItrqTool.Infrastructure.Reporting`) renders
`HtmlDiffGeneralDataReportData` to a self-contained interactive HTML report — same
JS-derives pattern and visual language as the CLQ/RLQ `HtmlQuestionDiffReportWriter`,
sharing `DiffReportParts` (see `diff-task-conventions`). Six
tabs: added / removed / changed / unchanged / current-sheet / previous-sheet.
Multi-row questions render their answer (D/E/F) and explanation (G) cells as a
compact per-cell list; changed questions render a per-cell diff grid (cell address,
text old→new with word-diff, DV old→new, CF old→new). Registered in CompositionRoot.

The Domain reporting record family consumed by this writer
(`HtmlDiffGeneralDataReportData` and its `HtmlDiffGeneralData*` members) lives in
`src/ItrqTool.Domain/Reporting/HtmlDiffGeneralDataReportData.cs` and the writer
interface `IHtmlGeneralDataDiffReportWriter` in the sibling file — authoritative
for signatures.

## Workflow JSON

```json
{
  "hierarchicalPath": "general-data-diff",
  "name": "General Data Diff",
  "tasks": [
    {
      "id": "diff-report",
      "type": "GeneralDataDiff",
      "inputs": {},
      "outputs": { "report": "general-data-diff.html" },
      "parameters": {
        "previousWorkbookFullFilename": "<path to previous year's workbook>",
        "currentWorkbookFullFilename": "<path to current year's workbook>",
        "previousConfigurationFullFilename": "<path to previous year's general-data-structure.json>",
        "currentConfigurationFullFilename": "<path to current year's general-data-structure.json>"
      }
    }
  ]
}
```

## Structure JSON (per-year, runtime input)

```json
{
  "sheetName": "General Data",
  "numberColumn": "B",
  "textColumn": "C",
  "answerColumns": ["D", "E", "F"],
  "explanationColumn": "G",
  "sectionRows": [
    "13:14, 15, 16(1), 17(1), 18(3), 21(2)",
    "26:27(4), 31"
  ],
  "additionalColumns": { "materialChange": "H" }
}
```

Each `sectionRows` entry has the format
`"<sectionRow>:<startRow>(<rowspan>), <startRow>(<rowspan>), ..."` where `rowspan`
is inclusive of the start row (so `18(3)` spans rows 18, 19, 20). The
`(<rowspan>)` is optional and defaults to 1, so `21` is equivalent to `21(1)`.

## Canonical types (Tasks-layer: `ItrqTool.Tasks.GeneralDataDiff`)

`GeneralDataAnswerCell`, `GeneralDataExplanationCell`, `GeneralDataQuestion` — see
`src/ItrqTool.Tasks/GeneralDataDiff/GeneralDataQuestion.cs` (source authoritative for
signatures). Each answer (D/E/F) and explanation (G) cell carries the captured DV/CF
fields, and `Rules` as the `CellRules` to compare. A `GeneralDataQuestion` spans multiple sheet
rows: `RowNumberLabels` holds the per-row column-B values and the question owns its
`AnswerCells`, `ExplanationCells` and `OtherCells`.

## Config and parser

`GeneralDataConfig` (in `ItrqTool.Tasks.GeneralDataDiff`) parses its `SectionRows`
strings into `IReadOnlyList<SectionDefinition>` via the `ParsedSections` derived
property. `GeneralDataQuestionParser.Parse(rows, config, messages, …)` is a public static
method that walks each section's enumerated questions and produces the list of
`GeneralDataQuestion`.

**Cell inclusion rule**: a cell joins its list if it holds a text **or a rule** (DV or CF) and is not covered by
a merged cell: the input cells of an empty workbook can be blank and still carry the rule the auditor changed. Texts
are kept as written. The question text comes from column C of the first row; a number or text in columns B/C of a
further row is one of the `OtherCells`; for the first row these hold the rules of the two cells only.

## Task-internal records (`ItrqTool.Tasks.GeneralDataDiff`)

`AddedQuestion`, `RemovedQuestion`, `AnswerCellChange`, `ExplanationCellChange`,
`ChangedQuestion`, `UnchangedQuestion`, `DiffResult` — see
`src/ItrqTool.Tasks/GeneralDataDiff/GeneralDataDiffResult.cs` (source authoritative
for signatures). Notes that the signatures alone don't make obvious:

- `AnswerCellChange` / `ExplanationCellChange` carry the **old and new cell** (null when only one year has it) plus
  the `TextChanged` / `DvChanged` / `CfChanged` flags; the mapping layer formats the rules. `AnswerCellChange` also has
  a `Column` field; the explanation column of each year is in the report data (`PreviousExplanationColumn`, …).
- `ChangedQuestion` flags `AnswerCellsChanged` / `ExplanationCellsChanged`
  independently of `TextChanged` / `NumberChanged`.
- `UnchangedQuestion.Question` is the **new-year** (current-side) question;
  `PreviousQuestion` is the matched **old-year** one.

## Diff engine

`GeneralDataDiffEngine.Diff(oldQuestions, newQuestions)` in
`ItrqTool.Tasks.GeneralDataDiff`; matching, texts and moved/renamed sections as in `diff-task-conventions`.

Per-cell diffing is invoked post-match via `DiffAnswerCells` and
`DiffExplanationCells`:

- Answer cells keyed by `(RowOffset, Column)`.
- Explanation cells keyed by `RowOffset`.
- Other cells via `QuestionCellsComparer`. DV and CF via `CellRules`, no muting.
- A cell present on one side but absent on the other is reported as an add/remove
  change entry with a null `OldText` or `NewText`.

## Parameters

Five, same shape as CLQ and RLQ:

- `previousWorkbookFullFilename` (required)
- `currentWorkbookFullFilename` (required)
- `previousConfigurationFullFilename` (required)
- `currentConfigurationFullFilename` (required)
- `reportTitle` (optional, defaults to "General Data Diff Report")

## DI registration

`HtmlGeneralDataDiffReportWriter` is registered in
`CompositionRoot.AddItrqToolServices`:

```csharp
services.AddSingleton<IHtmlGeneralDataDiffReportWriter, HtmlGeneralDataDiffReportWriter>();
```

## Architectural note — standalone parser (third-sibling trigger did NOT fire)

General Data deviates from the RLQ pattern by exposing the parser as a standalone
public static class (`GeneralDataQuestionParser`) rather than embedding it as a
private static method on the task class. The "third-sibling abstraction trigger"
did NOT fire: GD's multi-row question structure is sufficiently different from
CLQ/RLQ's one-row-per-question model that sharing parser code would force
accidental coupling.
