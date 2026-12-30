---
name: diff-task-conventions
description: Cross-sheet diff machinery shared by all questionnaire diff tasks (CLQ, RLQ, General Data). What is compared inside the configured sections and what is only named in a notice; the strict layout files with additionalColumns; the matching (QuestionMatcher, identical text always wins, +0.10 section and +0.10 number bonuses, base similarity only is reported, threshold 0.5); exact text comparison; moved questions vs renamed sections; DV (data validation) and CF (conditional formatting) capture, display and comparison incl. items behind dropdown references, several formats per cell and merged cells; the src/ItrqTool.Tasks/Shared helper inventory; the shared report parts (cell table, filter, notices, sheet-order tabs). Load when building or modifying any diff task, its layout file, engine, matching, DV/CF handling or report.
---

# Diff task conventions (cross-sheet)

This skill documents the machinery shared by every questionnaire diff task —
`ControlLevelQuestionDiffTask` (CLQ), `RiskLevelQuestionDiffTask` (RLQ), and
`GeneralDataDiffTask` (GD). Per-sheet specifics live in `clq-diff`, `rlq-diff`,
and `gd-diff`.

The diffs are step 2 of the yearly audit work: this year's empty auditor workbook against last year's, to find
**visible and invisible** changes. Input cells there hold placeholders or are blank with a rule on them.

The Domain reporting record families consumed by the HTML writers live under
`src/ItrqTool.Domain/Reporting/` (authoritative for signatures):
`HtmlDiffReportData.cs` (CLQ/RLQ report shape), `IHtmlReportWriter.cs`,
`HtmlDiffGeneralDataReportData.cs` (GD report shape),
`IHtmlGeneralDataDiffReportWriter.cs`, and `HtmlDiffCells.cs` (cells, cell changes, renames of both).

---

## What is compared, and what is only named

The configured sections are the boundaries. **Everything inside is compared; nothing outside is.** What is left
out is named once, as Info in the messages and in the report ("Not covered by this comparison"):
`DiffSheetReader.FindUncovered` (rules on blank cells: `IExcelStructureReader.GetRuleAreas`) lists per workbook the rows with text or a rule outside the sections, texts next to a
section or chapter name, and columns with content or a rule that the layout file does not name, plus the
sheets only one workbook has. `PairAdditionalColumns` adds the column names only one layout file has.

Per question: number, text, section (CLQ also chapter), and per cell text, DV and CF of the answer cell(s), the
requested explanation and the additional columns. The cells of number, question text and explanation prompt are
`DiffCells.RulesOf` cells (`RulesOnly`): their text is compared as a field of the question, their rules like any other. A row that the layout declares and the sheet does not have is
an Error in the messages; the task still succeeds.

`DiffSheetReader.ReadRows` completes `ReadRows` by one `ReadCells` block over the question rows, because the row
read leaves out blank cells that only hold a rule.

**Cells covered by a merged cell are not compared** (`ExcelCellStructure.IsCoveredByMerge`): text and rules left
there have no effect.

**A question cell with two DV rules** (`DiffSheetReader.FindOverlappingRules`) is compared by the rule Excel enforces and
gives a Warning in the messages and in the report's notices, once per workbook and rule pair (user decision 2026-12-28).

**A merged cell that spans several questions** (one overall rating per section) belongs to all of them.
`QuestionCellsComparer` compares it once, at the first matched question it spans in both years; comparing it in its
top row only would report it as gone as soon as the section gets a new first question.

## Layout files

One JSON file per workbook, read by `DiffLayoutFile.Parse<T>`; the config classes implement `IDiffLayout`.

- `additionalColumns` (optional): `{ "<name>": "<column letter>" }`. The names are free, except the four roles
  the diffs use themselves (`DiffCells.OwnRoles`). The years are paired **by name**, so a column may move.
- Two own columns clash only if the file gives both; a default nobody wrote never stops an older file.
- An unknown or repeated field, a column named twice, or something that is no column letter stops the task
  (`Succeeded: false`); all problems of a kind are named. A silently ignored field would leave a column uncompared.
- A new config property with a setter is automatically a known field.

---

## Matching and changes (shared by all three diff engines)

`QuestionMatcher.Match` pairs the questions one to one: text similarity per pair (computed in parallel), then
Hungarian assignment.

- **Base similarity is computed on `QuestionText` only.** No other text field takes part.
- **Bonuses** only help the assignment: **+0.10** for the same section, **+0.10** for the same question number.
- **Identical text always wins**: a pair with exactly the same text outweighs any combination of other pairs; next
  come texts that are the same apart from case and spacing.
- **Match threshold 0.5** on the score with bonuses; below it the questions are Added / Removed.

- **Twins** (same text, same section, e.g. "Please describe the measures") are settled among themselves afterwards:
  number, then equal cells, then order (`SettleTwins`).

### The base-vs-adjusted similarity invariant (lesson 11)

**The `SimilarityScore` reported in every result record is always the BASE score, never the one with bonuses.**
`SecondBestSimilarity` likewise.

### Texts

`DiffText.Same`: exact, including case and spacing. Only the line-break style (CR LF, CR, LF) is ignored. The
similarity never decides whether a text changed: it ignores case and spacing, so it is 1.0 for such changes.
Question numbers are compared trimmed.

### Moved or renamed

`HeaderRenames`: a section (or chapter) is **renamed** when its old name is gone, the new name did not exist
before, and all its matched questions went from the one to the other. That is reported once above the tabs, the
questions are not flagged. In every other case a question under another name has **moved** (`SectionChanged`,
`ChapterChanged`), and the report shows both names. A name that only one year has (blank header, or only one CLQ
layout file has `chapterRows`) is no move and is reported once like a rename.

---

## DV / CF capture, display, and comparison

Diff tasks read raw cell content and Excel structural metadata via
`IExcelStructureReader` (Domain), which exposes per-cell:

- `DataValidationType` — name of the ClosedXML `XLAllowedValues` enum value, or
  null if no data validation applies to the cell.
- `DataValidationFormula` — raw DV formula string (`dv.Value` == `dv.MinValue`
  from ClosedXML). Inline lists look like `"\"Yes,No,N/A\""`; range refs look
  like `"Sheet!$A$1:$A$5"`. Null if no DV rule applies.
- `ConditionalFormats` — **all** conditional formats that apply to the cell, in priority order (type, operator, two
  values each); null when none applies. The diffs use this list; the four single members below describe its first
  entry and serve the other tasks.
- `IsCoveredByMerge` — true for a cell of a merged range other than its first one; `CoveringRange` names that range.
- `IgnoredDataValidation` — a second, different DV rule on the cell, which Excel ignores; the `DataValidation*` members
  hold the enforced one.
- `ConditionalFormattingOperator` — name of the ClosedXML `XLCFOperator` enum
  value for the first matching conditional format, or null if none applies.
- `DataValidationOperator` — `dv.Operator.ToString()`; **null for `List`,
  `Custom`, and `AnyValue` DV types** (ClosedXML reports a meaningless `Between`
  sentinel for those, so we suppress it). Non-null for `WholeNumber`, `Decimal`,
  `Date`, `Time`, `TextLength` etc. with a real operator.
- `DataValidationFormula2` — `dv.MaxValue` when non-empty (populated for
  `Between`/`NotBetween` operators); null for single-value operators.
- `ConditionalFormattingType` — `cf.ConditionalFormatType.ToString()` (e.g.
  `"CellIs"`, `"Expression"`, `"ColorScale"`); null when no CF applies.
- `ConditionalFormattingValue` — first CF comparison value (`cf.Values[1].Value`
  when key 1 exists); null when no CF or no value (e.g. ColorScale/DataBar).
- `ConditionalFormattingValue2` — second CF comparison value (`cf.Values[2].Value`
  when key 2 exists); populated for `Between`/`NotBetween` CF; null otherwise.

(`ExcelCellStructure` / `ExcelRowStructure` signatures:
`src/ItrqTool.Domain/IExcelStructureReader.cs`.)

### Display

`CellRules` holds the rules of one cell and offers `DvDisplay` / `CfDisplay`. The task-class mapping layer
(`DiffReportMapping` and per task) stores them in the `*Display` fields of the reporting records (the writers render those strings
verbatim; no raw operator/type survives in a reporting record).

- **DV** — `DvDisplayFormatter.FormatFull(dvType, dvOperator, dvFormula, dvFormula2)`:
  - `null` type or `AnyValue` → `"—"`. The overload with `listItems`, which the diffs use, shows `AnyValue` as
    `"Any value"` (a rule that only has an input message) and appends the items behind a reference:
    `"List: Lists!$A$1:$A$2 (A | B)"`.
  - `List` → `"List"`, `"List: A | B | C"` (inline list parsed out), or
    `"List: <ref>"` (range reference).
  - `Custom` → `"Custom: <formula>"`.
  - `WholeNumber`/`Decimal`/`TextLength` → Excel-words
    `"{type}, {operator}, {value}"` (e.g. `"Decimal, greater than, 0"`); for
    `Between`/`NotBetween`, `"{value} and {value2}"`.
  - `Date`/`Time` → same shape, each value converted from the raw Excel serial
    via `DateTime.FromOADate` (invariant culture; ISO date / 24h time; an
    unparseable value passes through unchanged).
- **CF** — `CfDisplayFormatter.Format(cfType, cfOperator, cfValue, cfValue2)`:
  - `null` type → `"—"`.
  - `CellIs` → `"{operator} {value}"` (e.g. `"greater than 5"`); for
    `Between`/`NotBetween`, `"{value} and {value2}"`.
  - `Expression` → `"Formula: <value>"`.
  - text conditions → `text contains "<"` etc.; blank, error and duplicate conditions in words.
  - any other CF type → the type name, with its values if it has any (non-throwing fallback).
  - `FormatAll` joins all formats of a cell with `"; "`.

(`FormatDv`, the old 2-arg type-name-only DV formatter, was retired in favour of
`FormatFull`.)

### Comparison (detect-everything — no muting)

**Formulas are compared relative to their cell.** Excel stores the formula of a rule as it reads in the first cell of
its area, so `LEN(D4)<=500` becomes `LEN(D5)<=500` when a row is inserted above. The reader supplies both forms
(`DataValidationRelativeFormula`, `ExcelConditionalFormat.RelativeValues`, R1C1 notation); the relative ones are
compared, the written ones shown. `CellRules.DvDisplays` / `CfDisplays` add the distances if both read the same.

The diff engines are maximal change-detectors (see CLAUDE.md "Detect-everything").
Comparison is on the **raw** captured fields, via the shared comparers:

- **DV** (`DvComparer.IsDvChangedFull`): changed if **any** of type, operator,
  first value (`DvFormula`), or second value (`DvFormula2`) differs. For `List`
  DV, members are compared by **parsed-member value equality** (order- and
  formatting-insensitive), not raw-formula string equality. **Items behind a reference** (range or defined name)
  are read by `DiffSheetReader.ReadLists` and count as part of the rule: the reference can stay the same while the
  list changes. They are compared as written, trailing spaces included. The diffs classify a source with
  `DropdownSource`, which maps the kinds of the validators' `DvListParser.ClassifySource` (the rule is the same since
  2026-12-30: one quoted literal is an inline list, whatever it contains; brackets outside a quoted sheet name are a formula). If they cannot be read, a Warning says that only the reference was compared. Date/Time DV detection
  runs on the **raw Excel serial** — display conversion does not affect detection.
- **CF** (`CfComparer.IsCfChanged`): changed if **any** of type, operator, first
  value (`CfValue`), or second value (`CfValue2`) differs, in any format of the cell; one more, one less or another
  order counts too. Colour scales, data bars, icon sets, top/bottom and date formats are compared by
  `ExcelConditionalFormat.Details`, which has all their thresholds. How a format looks (colours) is not compared.
- **No muting whatsoever.** The former List-CF mute (CF ignored when the old DV
  type was `"List"`) has been **removed**. CF on List/dropdown cells is compared
  like any other cell. This applies uniformly to CLQ, RLQ, and GD.

---

## Shared helpers — `src/ItrqTool.Tasks/Shared/`

| Helper | Purpose |
|---|---|
| `DiffLayoutFile`, `IDiffLayout` | strict reading of the layout files |
| `DiffSheetReader` | rows incl. blank cells with a rule, dropdown items, notices, additional columns |
| `DiffCells`, `DiffCell`, `DiffCellChange` | one cell of a question by role and row offset, and its comparison |
| `QuestionCellsComparer` | the cells of all matched questions, merged ones once |
| `DropdownSource` | kind of a dropdown source (via `DvListParser`) |
| `CellRules` | DV rule with items plus all CFs of a cell: comparison and display |
| `DiffText` | text equality |
| `QuestionMatcher`, `TextSimilarity`, `HungarianAlgorithm` | matching (`QuestionnaireValidation.Alignment` has its own copy for the validators) |
| `HeaderRenames` | renamed vs moved |
| `DiffReportMapping` | shared mapping to the report records and messages |
| `DvComparer`, `CfComparer`, `DvDisplayFormatter`, `CfDisplayFormatter` | field-level comparison and display; also used outside the diffs, so extend by overload |

Records, parsers and the post-match comparison stay per sheet.

---

## Reports (shared HTML writer behaviour)

`DiffReportParts` (Infrastructure) holds the CSS and JavaScript both writers use: the word diff, the cell table with
real addresses, the notes above the tabs, the badges and the **filter by kind of change** in the Changed tab. If two
texts have the same words, the spaces are compared and shown (`·`, `⍽` no-break space, `⇥`, `↵`, `[U+200B]`). Each
page defines `cellsOf` and `cellChangesOf` for its data. All texts pass `escPlain` / `esc`.

### Sheet-order tabs


The CLQ/RLQ writer (`HtmlQuestionDiffReportWriter`) and the GD writer each render
two additional tabs, **"Current sheet"** and **"Previous sheet"**, that show
every question of the respective workbook in sheet-row order. Per entry: a status
badge (added / changed / unchanged on the current side; removed / changed /
unchanged on the previous side), inline section/chapter separator rows, and
click-to-expand detail cards. Entry data is **derived in JS at init time** from
the existing `added` / `removed` / `changed` / `unchanged` arrays — there are no
new JSON fields. Filter behaviour: separators are always visible; detail rows
track their parent entry's filter state.

---

## Duplicate-and-defer

Shared code is extracted only after a duplication has proven identical and stable. That was the case for the matching,
similarity, layout reading and report scripts of the three question diffs (package 2 of the bug hunt, 2026-12-29).
What differs stays per sheet: records, parsers, and the General Data cell model (see `gd-diff`).
