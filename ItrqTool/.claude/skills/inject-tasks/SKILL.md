---
name: inject-tasks
description: Inject (carry previous-year values into the current-year template) tasks — ControlLevelQuestionInject_v02_to_v01, RiskLevelQuestionInject_v01_to_v02, RiskLevelQuestionInjectED_v01_to_v02 (entity ED, three answer arms total/Holding/EBOe), GeneralDataInject_v01_to_v02, the parameter-driven CellRangeInject, and StaticValueInject (fixed values from a JSON values file, valuesFullFilename, into several sheets; StaticValueFileParser, typed entries number/text/boolean/date/empty, [[↵]] line-break placeholder, PopulateSheets/SheetWriteBatch), and StaticValidationRuleInject (sets/clears data-validation rules from a JSON rules file, validationRulesFullFilename; StaticValidationRuleFileParser, typed lowercase rules wholeNumber/decimal/textLength/date/time/list/custom, "rule": null clears, no anyValue; ApplyValidationRules/SheetRuleBatch/DvWriteEntry/DvRuleSpec; existing-value Warnings; chained before StaticValueInject). The shared shape (StaticFileSource ×2 → inject → StaticFileSink, IExcelTemplateWriter, no File.*/SaveAs in the task), the worksheet-structure gate, CrossFormatAligner vs GdInjectAligner (qid-join + QidJoinSimilarityThreshold), the CrossYearOutcome → cells/messages table, InjectionValueGuard (DV-conformance gate for answer writes, widen Info note, skip severities), the BLG-0079 text-drift Warning via DriftMessageFormatter, inject config files (rlq-inject-config, rlq-ed-inject-config + rlq-ed-v0x-columns-config, gd-inject-config, clq-inject-config carry-forward), CellRangeInject mappings grammar, the StaticValueInject values-file format and the StaticValidationRuleInject rules-file format. Load when working on any inject task, mapper, inject config, or inject trial workflow.
---

# Inject tasks — previous-year values → current-year template

An inject task reads the **previous-year response** and the **current-year (empty) template**,
decides which previous values belong to which current cells, and writes a populated copy of the
template to its working-dir `output`. It never writes in place and performs **no `File.*` /
`SaveAs`** itself: writes go through `IExcelTemplateWriter.Populate` (or `PopulateSheets` for several
sheets in one save; preserves the template cell's
alignment and number format; a `CellWriteEntry.TypedValue` is written natively), and final
placement is the downstream `StaticFileSink`'s job.

Per Version Contract Permanence (CLAUDE.md), each shipped **version pair** (e.g. RLQ v01→v02) is a
frozen read/write contract: refactor freely, but the pair's cells and messages must not change.

## Task inventory

| TaskType | Class (namespace folder) | Source → target | Config (`configurationFullFilename`) | Schemas checked |
|---|---|---|---|---|
| `ControlLevelQuestionInject_v02_to_v01` | `ControlLevelQuestionInjectV02ToV01Task` (`ControlLevelQuestionInject/`) | CLQ v02 → CLQ v01 | `configs/clq-inject-config.json` | `clq-v02` (source), `clq-v01` (target) |
| `RiskLevelQuestionInject_v01_to_v02` | `RiskLevelQuestionInjectV01ToV02Task` (`RiskLevelQuestionInject/`) | RLQ v01 → RLQ v02 | `configs/rlq-inject-config.json` | `rlq-v01`, `rlq-v02` |
| `RiskLevelQuestionInjectED_v01_to_v02` | `RiskLevelQuestionInjectEDV01ToV02Task` (`RiskLevelQuestionInjectED/`) | RLQ-ED v01 → RLQ-ED v02 | `configs/rlq-ed-inject-config.json` | `rlq-ed-v01`, `rlq-ed-v02` |
| `GeneralDataInject_v01_to_v02` | `GeneralDataInjectV01ToV02Task` (`GeneralDataInject/`) | GD v01 → GD v02 | `configs/gd-inject-config.json` | `gd-v01`, `gd-v02` |
| `CellRangeInject` | `CellRangeInjectTask` (`Tasks/`) | any → any, address-mapped | none (inline parameters) | none |
| `StaticValueInject` | `StaticValueInjectTask` (`Tasks/`, parser in `StaticValueInject/`) | JSON values file → any, one or more sheets | none (`valuesFullFilename` is user data, not shipped) | none |
| `StaticValidationRuleInject` | `StaticValidationRuleInjectTask` (`Tasks/`, parser in `StaticValidationRuleInject/`) | JSON rules file → DV rules of any template, one or more sheets (values untouched) | none (`validationRulesFullFilename` is user data, not shipped) | none |

The four questionnaire injects share one contract: parameter `configurationFullFilename` (absolute,
or relative to `AppContext.BaseDirectory`); inputs `previousResponse`, `currentTemplate`; output
`output`. The inject config names the two **validation configs** (`CurrentConfigFilename`,
`PreviousConfigFilename`), resolved relative to the inject config's own directory; their column
letters and parse layout are reused. (Since GD and RLQ validation moved to structure files —
`configs/gd-v0x.json`, `configs/rlq-v0x.json` — those validation configs are **legacy, read by inject
only**; do not delete or edit them. `StructureFileLegacyParityTests` / `GdStructureLegacyParityTests` pin
that both state the same letters and rows. ED
is the exception: its `rlq-ed-v0x-columns-config.json` files are standard RLQ config shapes carrying
ED letters, used only by the inject — there is no ED validation task.)

**`Succeeded:false`** only for: missing parameter/input, missing or invalid config files (incl. ED's
`CollisionsWith` letter collisions), an inject structure-gate AssetError **or Mismatch** (Mismatch
findings are emitted as Error messages and nothing is written — unlike validation, where a Mismatch is
a report finding), a parse Error, or an unexpected exception (e.g. a missing worksheet). Skips, drift
and ambiguity are **messages**, never failures — a partial deliverable still ships.

**All seven injects:** a cell of the target with two data-validation rules, on any sheet, gives a Warning; the output keeps
the rule Excel enforces (`OverlappingRules`, see `.claude/rules/tasks.md`). In a chain only the first inject warns.

Trial workflows (all `StaticFileSource ×2 → inject → StaticFileSink`): `workflows/clq-inject-trial.json`,
`rlq-inject-trial.json`, `rlq-ed-inject-trial.json`, `gd-inject-trial.json`, `cell-range-inject-trial.json`;
`static-value-inject-trial.json` has one source (`StaticFileSource → StaticValueInject → StaticFileSink`; its
template and `values.json` under `trial-workbooks/static-value-inject/` are written by the integration test);
`static-validation-rule-inject-trial.json` chains `StaticFileSource → StaticValidationRuleInject → StaticValueInject →
StaticFileSink` (fixtures `target_template.xlsx`, `rules.json`, `values.json` under
`trial-workbooks/static-validation-rule-inject/`, written by the integration test).
The sink's `destinationFileName` accepts `[[fileNameInclExt]]` / `[[fileNameExclExt]]` (the input's name) and
`[[lastModifiedTimestamp]]` (case-insensitive) → the input file's local **last-write** time as `yyyyMMdd-HHmmss`
(not creation time: NTFS tunneling); the former `[[timestamp]]` fails with a "was renamed" message. Unknown or
malformed `[[…]]` tokens fail the sink and nothing is placed (details: `file-tasks` skill). The trial
workflows use fixed names.

## Alignment → outcomes

RLQ, RLQ-ED and CLQ align with **`CrossFormatAligner.Align<TCur,TPrev>`** — the validation core's
cross-year matcher (QuestionText similarity + section/number bonuses, Hungarian, threshold 0.50, XrefId
key-join, locked reconciliation table) lifted to two record types and with no template arm.
GD aligns with **`GdInjectAligner`**: a pure qid-join (no matcher); same-qid pairs whose texts differ
are kept as `Agree` iff `TextSimilarity` ≥ `GdInjectConfig.QidJoinSimilarityThreshold` (default 0.50,
range 0–1), else `SameXrefIdTextDiverged`. GD never yields `XrefIdConflict` / `NewXrefIdWithLookalike`.

| `CrossYearOutcome` | Cells | Messages |
|---|---|---|
| `Agree` | the per-task writes below | drift Warning if the texts are not Ordinal-identical |
| `XrefIdConflict` / `NewXrefIdWithLookalike` / `SameXrefIdTextDiverged` | none | ONE Warning `… ambiguous previous match (<Outcome>) — left untouched.` (GD's `SameXrefIdTextDiverged` gets its own Warning with the score and both excerpts) |
| `Neither` / `NotEvaluatedMalformedKey` | none | none |

**Drift Warning (BLG-0079 / BLG-0077).** On an `Agree` whose `OriginalText` differs (Ordinal — a
case- or spacing-only change still counts), the mapper emits exactly one Warning per question, before
any cell work: `question text changed since the previous year (similarity 0.xxxx) — treated as the
same question; previous values carried forward`, with both texts excerpted around the drift.
Rendering is shared in `Shared/DriftMessageFormatter` (four-decimal invariant score, `unknown` when
null); addressing is per track (`Row {n} (xref …)` for RLQ/CLQ, `Question {xref} (row …)` for GD).

## The answer-write gate — `InjectionValueGuard`

Every answer write goes through `Shared/InjectionValueGuard.Evaluate` against a **full DV rule**
(`TargetDvInfo`: type, operator, both formulas, resolved List vocabulary — inline parsed, range-ref /
named-range resolved by `DvRangeRefResolver`). **Which cell's DV** is task-specific and part of each
VCP contract — do not "correct" it:

| Task | Cell written | DV rule read from |
|---|---|---|
| RLQ, GD | previous-answer column G | the template's **current-answer column H** (same row / answer anchor row) |
| RLQ-ED | G / H / I (per arm) | the current-answer columns J / K / L (see the arm table below) |
| CLQ carry-forward | answer column H | H itself |
| CellRangeInject | each mapped target cell | that same cell |
| StaticValueInject | each listed target cell (per sheet) | that same cell — as the template has it; to gate against new rules, run StaticValidationRuleInject first |

Gate steps:

1. **Blank source → omit**, no message (checked before the guard). *CellRangeInject differs: a
   blank source is written, clearing the target. So does StaticValueInject's `empty` entry. The cleared cell is
   really blank (`ISBLANK`, `COUNTA`), not an empty text.*
2. Category pre-gate: numeric source → Date/Time target, or Date/Time source → numeric target →
   Skip, **Error**.
3. `DvConformanceEvaluator` on the source **TextValue** (never a re-stringified native), with the
   source `NativeValue` as a locale-safe numeric/date hint (a native `DateTime`/`TimeSpan`/serial is
   compared for a Date/Time target, so a date rendered in a non-US culture is not skipped): Conformant → **Inject**; NotConformant →
   Skip, **Error** (`value '…' does not conform to the target data-validation rule (<rule>)`);
   unresolvable List → Skip, **Warning**; NotCheckable → Inject if the target is a recognised
   value-typed rule (WholeNumber/Decimal/TextLength/Date/Time), else Skip, **Warning**.
4. On Inject, a WholeNumber → Decimal pair also emits an **Info** "answer type widened … written as-is".

A skip omits only that cell; the task continues and still succeeds.

## Per-task writes (on `Agree`)

**RLQ v01→v02** (`RlqInjectMapper`, reference-only, no carry-forward): previous answer **H → G**
(typed native, guarded against H's DV); previous current-explanations **K → J**, per row, position-aligned, text
(row-count mismatch → overlap written + one Warning); provided-by **O → P**, text, once at the anchor
row. Column M (how-explanation) is never written.

**RLQ-ED v01→v02** (`RlqEDInjectMapper`, entity ED: three answer columns per version). Column letters
come from `rlq-ed-v01-columns-config.json` / `rlq-ed-v02-columns-config.json` (standard RLQ config
shapes with ED letters: answer J, explanations M/N/O, material change P, …) plus the ED-only keys in
`rlq-ed-inject-config.json`. Three **independent** answer arms (`RlqEDAnswerArm`), each a clone of
the RLQ H→G arm, each guarded against the DV of its v02 current-answer column (right-hand column); all their messages carry a
`[answer]` / `[answer (Holding)]` / `[answer (EBOe)]` prefix, and a skip in one arm never blocks another:

| Arm | Source (v01) | Target written (v02) | Target DV read from (v02) |
|---|---|---|---|
| Answer | `AnswerColumn` (J) | `PreviousAnswerColumn` (G) | `AnswerColumn` (J) |
| Holding | `SourceHoldingAnswerColumn` (K) | `TargetHoldingAnswerColumn` (H) | `TargetHoldingDvColumn` (K) |
| EBOe | `SourceEBOeAnswerColumn` (L) | `TargetEBOeAnswerColumn` (I) | `TargetEBOeDvColumn` (L) |

Then the standard explanation (O → N) and provided-by (S → T) writes. `RlqEDInjectConfig.Validate()`
requires distinct ED letters, and `CollisionsWith(v01Config, v02Config)` fails the task if any ED
letter equals a standard-config letter on the same side.

**GD v01→v02** (`GdInjectMapper`, reference-only): per **answer**, not per question — current and
previous answers are paired by `AnswerId` inside the matched question; an unpaired current answer is
left untouched. Per pair: previous answer → previous-answer column (typed, guarded against the
current-answer column's DV at the answer anchor row), current-explanations → previous-explanation column (position-aligned), provided-by
(once at the answer anchor row). Letters come from the `gd-v0x-validation-config.json` files.
These two files and `schemas/gd-v0x.structure.json` are **legacy, read by GD inject only**: GD validation
moved to the single structure files `configs/gd-v0x.json` (see `gd-validation`); GD inject keeps the legacy
pair until it migrates — do not delete or edit them.
Likewise `configs/clq-v0x-validation-config.json` and `schemas/clq-v0x.structure.json` are **legacy, read by CLQ
inject only** since CLQ validation moved to `configs/clq-v0x.json` plus node settings (see `clq-validation`).

**CLQ v02→v01** (`ClqInjectMapper`): always the **reference** writes into the v01 template — previous
answer → F, a merged explanation → G (`ExplanationStrengthsPrefix` + strengths and
`ExplanationWeaknessesPrefix` + weaknesses, joined by `ExplanationMergeSeparator`; `{nl}` in these
config strings becomes a newline), provided-by → M. **Carry-forward** (only when
`CarryForwardEnabled` and the previous answer-stability equals `StabilityTriggerToken`, e.g. `"No"` =
"will not change") additionally writes answer → H (guarded, **untyped string** write), strengths → I,
weaknesses → J. Every write is non-blank-or-omit.

## CellRangeInject (parameter-driven)

No config file, no alignment, no structure gate. Parameters: `sourceSheetName`, `targetSheetName`,
`mappings`; inputs `source`, `targetTemplate`; output `output`. `mappings` is a `;`-separated list of
`SRC->TGT` tokens where each side is a cell or an A1 range (whitespace around `->` allowed), e.g.
`"B2:B4->G2:G4; D2->I2"`; source and target ranges must have the same dimensions
(`CellMappingParser`; grammar or dimension errors, and two different sources for one target cell, fail before any IO). Each non-blank source value is
guarded against its target cell's DV and written natively (`TypedValue`); a skip is reported as
`<A1>: <reason>`. Missing sheets fail the task, with the available sheet names logged.

## StaticValueInject (values from a JSON file)

Sibling of CellRangeInject: same target side (DV gate per cell, native typed write, formats kept, no
structure gate), but the values come from a user-supplied JSON file, not a source sheet, and may target
**several sheets**. Parameter `valuesFullFilename` (absolute or relative to `AppContext.BaseDirectory`;
not shipped in `configs/`); input `targetTemplate`; output `output`. There is no sheet parameter:
every sheet name is in the file.

```json
{ "sheets": [
    { "sheetName": "RLE", "comment": "optional", "entries": [
        { "address": "G2", "type": "number",  "value": 42 },
        { "address": "I2", "type": "text",    "value": "Line 1[[↵]]Line 2", "comment": "optional" },
        { "address": "K2", "type": "boolean", "value": true } ] },
    { "sheetName": "General Data", "entries": [
        { "address": "H5", "type": "date",  "value": "2025-12-31" },
        { "address": "J2", "type": "empty", "value": null } ] } ] }
```

**Parsing (`StaticValueInject/StaticValueFileParser`)** is strict and collects every error before any
workbook IO; any error fails the task. Property names match case-insensitively; unknown and repeated
properties are errors. `type` is exactly one of `number`, `text`, `boolean`, `date`, `empty` and `value`
(always required) must be its JSON kind: number / non-empty string / `true`·`false` / `yyyy-MM-dd`
string / `null`. A single A1 cell per entry (A1..XFD1048576, no ranges); a sheet named twice
(case-insensitive) or an address twice on one sheet is an error. Messages are addressed
`sheets[i] '<sheet>' entries[j] (<A1>): …` (0-based).

**Text values:** the placeholder `[[↵]]` (U+21B5) and `\n` become a single LF (Excel's Alt+Enter);
`\r` is dropped (`\r\n`, lone `\r` → LF); `\t` is kept; other control characters, any other `[[…]]`
and a leftover `[[` / `]]` are errors (the `file-tasks` placeholder grammar). A bare `↵` is plain text.
The break shows only if the template cell has Wrap Text on (the writer keeps the template's alignment).

**Task flow (`Tasks/StaticValueInjectTask`):** parameter/input/file checks → parse → `GetWorksheetNames`
once; **every missing sheet** (case-insensitive) is listed in one Error with the available names and
nothing is read or written → per sheet `ReadCells` + `Shared/TargetCellDvResolver` (shared with
CellRangeInject) → gate each entry → one `IExcelTemplateWriter.PopulateSheets` (template opened and
saved once; a fully skipped sheet still gets an empty `SheetWriteBatch`) → Info
`Injected N cell(s) into M sheet(s) ('…') from '<file>'.`

| `type` | written `Value` / `TypedValue` | guard `sourceText` / `sourceDvType` / `sourceNative` |
|---|---|---|
| `empty` | `""` / null | guard bypassed — always clears (CellRangeInject's blank rule) |
| `number` | raw JSON literal / `double` | literal / `"Decimal"` / `double` |
| `boolean` | `TRUE`·`FALSE` / `bool` | same text / null / `bool` |
| `text` | normalised string / string | string / null / null |
| `date` | ISO string / `DateTime` | ISO string / `"Date"` / `DateTime` |

The `sourceDvType` engages the guard's category pre-gate (a `number` into a Date/Time cell, a `date`
into a WholeNumber/Decimal cell → Skip, Error). Task-local addition (strict posture): a `text` value
into a WholeNumber/Decimal/Date/Time cell → Skip, Error `text value not injected into a numeric/date
cell; use type "number" or "date"` — the guard alone would accept `"42"` and leave text in a number
cell. A target with no DV / AnyValue takes any value. An entry for a cell hidden in a merged area, `empty` included, is
not written and not counted: Warning `'<sheet>'!G3: not written, because the merged area G2:G4 hides this cell; use G2.`
(CellRangeInject does the same; there a blank source cell gives no Warning). Skips are `'<sheet>'!<A1>: <reason>` and never
fail the task.

## StaticValidationRuleInject (data-validation rules from a JSON file)

Sibling of StaticValueInject that writes **rules, not values**: sets or clears the DV rule of cells/ranges in one or
more sheets of a copy of the template; cell values and formats are untouched. Kept separate on purpose so it is
always clear which rules a value is gated against: chain `StaticValidationRuleInject → StaticValueInject` and the
values are gated against the new rules. Parameter `validationRulesFullFilename` (absolute or relative to
`AppContext.BaseDirectory`; not shipped); input `targetTemplate`; output `output`. No structure gate.

```json
{ "sheets": [ { "sheetName": "RLE", "comment": "optional", "rules": [
    { "address": "G2:G40", "rule": { "type": "list", "values": ["Yes", "No", "N/A"] } },
    { "address": "H2:H40", "rule": { "type": "wholeNumber", "operator": "between", "min": 1, "max": 10 } },
    { "address": "I2",     "rule": { "type": "list", "source": "Lists!$A$1:$A$5" }, "comment": "optional" },
    { "address": "K7",     "rule": null } ] } ] }
```

**Parsing (`StaticValidationRuleInject/StaticValidationRuleFileParser`)** — strict, all errors collected before any
workbook IO, addressed `sheets[i] '<sheet>' rules[k] (<range>): …`. Property names case-insensitive; `type` and
`operator` exact lowerCamel, mapped 1:1 to the ClosedXML names the reader reports. Shared helpers with the values
parser: `Shared/StrictJson` (property lookup, comment check, "got …" descriptions) and `Shared/A1Address`
(`TryParseCell`, `TryParseRange` → `A1Range`).

| `type` | properties | written (`DvRuleSpec`) |
|---|---|---|
| `wholeNumber` / `textLength` | `operator`, `min` (+`max`): JSON integers (`textLength` ≥ 0) | WholeNumber / TextLength, integer text |
| `decimal` | `operator`, `min` (+`max`): JSON numbers | Decimal, invariant `"R"` text |
| `date` | `operator`, `min` (+`max`): `yyyy-MM-dd` | Date, OADate serial |
| `time` | `operator`, `min` (+`max`): `HH:mm` / `HH:mm:ss` | Time, day fraction |
| `list` | exactly one of `values` (strings; no `,` `"` or control chars, no duplicates, ≤ 255 chars joined) or `source` (range ref / defined name; a leading `=` is dropped; a formula that names a sheet, such as `OFFSET(Lists!$A$1,…)`, is refused: give it a defined name) | List, `"\"a,b\""` or the source |
| `custom` | `formula` (a leading `=` is dropped) | Custom |

Operators: `between`, `notBetween` (need `min` and `max`, `min` ≤ `max`), `equalTo`, `notEqualTo`, `greaterThan`,
`lessThan`, `equalOrGreaterThan`, `equalOrLessThan` (`max` forbidden). Properties that do not fit the type are
errors. **`"rule": null` clears**; there is deliberately **no `anyValue`** (its error points to `null`), so no
AnyValue records are ever written (they would show as `AnyValue` vs `—` in later diffs and rule comparisons).
Addresses: a cell or range within A1..XFD1048576, normalised top-left first; at most 100,000 cells per item;
items on one sheet must not overlap. No rule extras: every written rule gets ignore blank, in-cell dropdown, a
Stop alert and no messages, and replaces the old rule completely (messages included).

**Task flow (`Tasks/StaticValidationRuleInjectTask`):** parameter/input/file checks → parse → `GetWorksheetNames`
once; every named sheet **and every sheet a list `source` range ref names** must exist (all listed in one Error,
nothing read or written) → per sheet one `ReadCells` over the rule ranges →
- clear item: Warning `'<sheet>'!<range>: no data-validation rule to clear` when no cell had a rule;
- set item whose cells are all hidden in merged areas → Warning that the rule has no effect; the rule is still written;
- set item: log old → new (`DvDisplayFormatter.FormatFull`); the new rule's vocabulary is resolved through
  `TargetCellDvResolver` (a synthesised cell — inline parsed, range-ref/named resolved **from the template as it
  is**); a list that resolves to no values → one Warning, rule still written; every non-blank existing value is
  checked with `DvConformanceEvaluator` (text + `NativeValue`) — NotConformant → Warning `existing value '…' does
  not conform to the new data-validation rule (…); value kept` (at most 20 per item, then `… and N more`, all logged)
→ one `IExcelTemplateWriter.ApplyValidationRules` (`SheetRuleBatch` of `DvWriteEntry(range, DvRuleSpec?)`) → Info
`Set X data-validation rule(s) and cleared Y in M sheet(s) ('…') from '<file>'.`

**Writer:** `ClosedXmlTemplateWriter.ApplyValidationRules` resolves every sheet first (missing → one
`ArgumentException`, no output), then per entry `range.Clear(XLClearOptions.DataValidation)` and, for a rule,
`range.CreateDataValidation()`. ClosedXML splits a larger existing rule correctly: only the named range changes
(pinned by `ClosedXmlTemplateWriterValidationRuleTests`).
## Tests

Unit: `tests/ItrqTool.Tasks.Tests/{ControlLevelQuestionInject,RiskLevelQuestionInject,RiskLevelQuestionInjectED,GeneralDataInject,CellRangeInject,StaticValueInject,StaticValidationRuleInject}/`
(mappers, configs, asset tests, the values- and rules-file parsers) plus `CellRangeInjectTaskTests.cs` /
`StaticValueInjectTaskTests.cs` / `StaticValidationRuleInjectTaskTests.cs`; the writer's `PopulateSheets` and
`ApplyValidationRules` in `tests/ItrqTool.Infrastructure.Tests/ClosedXmlTemplateWriter{,ValidationRule}Tests.cs`. End-to-end:
`tests/ItrqTool.Integration.Tests/{ClqInject,RlqInject,RlqEDInject,GeneralDataInject,CellRangeInject,StaticValueInject,StaticValidationRuleInject}/`
— the permanent VCP guardrails for each pair (incl. ED wrong-version halts and policy arms).
