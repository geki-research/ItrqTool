---
name: identity-check
description: Identity check tasks — ControlLevelQuestionIdentityCheck, RiskLevelQuestionIdentityCheck (incl. the entity ED variant) and GeneralDataIdentityCheck. They compare THIS year's empty auditor template with LAST year's empty template, id first, and report every cross-reference id (XrefId) that may no longer mean the same question — wording changed under the same id, conflict / swapped ids (the new wording matches another previous question), new id with known wording (renumbered or mistyped id), unusable ids — plus GD answer ids within each question. Covers IdentityCheckEngine (settled-question rule, lookalikeThreshold, ties), the sheet readers (ClqIdentitySheet, RlqIdentitySheet, GdIdentitySheet), IdentityCheckRunner (parameters, per-year header gate, chapter/section name stop), IdentityReportBuilder, the HTML report (HtmlIdentityCheckReportData, HtmlIdentityCheckReportWriter), the CLQ/RLQ structure files configs/clq-v0x.json, rlq-v0x.json, rlq-ed-v0x.json (ClqStructure, RlqStructure, StructureParts, StructureNameCheck), trial workflows and tests. Load when working on any identity check task, its engine or report, or the CLQ/RLQ structure files.
---

# Identity checks — this year's empty template vs last year's

**Why they exist.** Response validation trusts the XrefId when the response text equals the template text
(standard rule "auditor rewording", PO decision 2026-12-14). A key the auditor reused for a different question
is therefore no longer noticed there, and answers would be compared with an unrelated question. These tasks
check the auditor's templates instead. They are fully separate from validation, diff and inject: they change
nothing those tasks do and feed nothing into them.

| TaskType | Class | Structure files (one per version and reference year) |
|---|---|---|
| `ControlLevelQuestionIdentityCheck` | `Tasks/ControlLevelQuestionIdentityCheckTask` | `configs/clq-v01.json`, `clq-v02.json` |
| `RiskLevelQuestionIdentityCheck` | `Tasks/RiskLevelQuestionIdentityCheckTask` | `configs/rlq-v01.json`, `rlq-v02.json`, `rlq-ed-v01.json`, `rlq-ed-v02.json` |
| `GeneralDataIdentityCheck` | `Tasks/GeneralDataIdentityCheckTask` | `configs/gd-v01.json`, `gd-v02.json` (the GD validation files) |

Inputs `currentTemplate`, `previousTemplate` (empty templates only); output `report` (HTML). Parameters:
`currentStructureFullFilename`, `previousStructureFullFilename` (required; resolved like other configs),
`lookalikeThreshold` (optional, invariant decimal 0–1, default 0.80), `reportTitle` (optional). Each file states
its own version, so **any version pair** works (CLQ v02→v01, RLQ/GD v01→v02, same version). The tasks are thin;
`IdentityCheck/IdentityCheckRunner` holds the body. Trial workflows: `workflows/{clq,rlq,gd}-identity-check-trial.json`.

## Comparison (`IdentityCheck/IdentityCheckEngine`, pure)

Id first — **not** `AlignmentEngine` / `CrossFormatAligner`: they accept a rewording above 0.50 as agreement and
assign by text one-to-one, which pairs look-alike questions wrongly. Measured on the 2025 template: distinct CLQ
questions ≤ 0.74 similar, distinct RLQ questions up to 0.995 ("number 1/2/3 main reason"), 27 GD pairs identical.

- An `IdentityItem` has `Id` (exactly as validation/inject join: Ordinal, CLQ untrimmed), `Wording` (shown; any
  Ordinal difference is flagged) and `MatchText` (compared for lookalikes; = Wording except GD questions).
- **Settled:** a previous item whose id continues with identical MatchText. Settled items are never candidates —
  this is what keeps near-identical families quiet.
- Same id, same MatchText → `Unchanged`. Same id, different: best **unsettled** other previous item ≥ threshold
  and better than the id's own → `Conflict` (`Swapped` when the two ids point at each other); else a different
  Wording → `WordingChanged` (every change, no threshold; tagged when only spacing/case differs, noted "very
  different" below 0.5); identical Wording → `Unchanged` (GD: only answer types differ; reported at answer level).
- New id: best unsettled previous item ≥ threshold → `NewIdLookalike` (tag when the ids differ only in
  spacing/case); else `NewId` with the closest previous item, unflagged. Retired ids list who claims them.
- Ties: all best candidates, ordered same number, same section, row. Scores: `Alignment/TextSimilarity.Score`.
- Unusable (excluded): blank, duplicated within a template (every row), no wording, GD unparseable. A current id
  that is unusable last year → `NotComparable`.

## Sheet readers (`IdentityCheck/*IdentitySheet`)

- **CLQ:** shared `QuestionParser` over `ClqStructure.ToLayout()`; wording = text without the `1.2)` prefix
  (`QuestionNumberParser`); section shown as "chapter / section".
- **RLQ / RLQ-ED:** `RlqV01/V02QuestionParser` with `RlqStructure.ToV0xConfig(...)` — same grouping as validation
  (a contiguous run of one id; the same id again later, or on the next row with a question number or text of its own, is a
  Duplicate).
- **GD:** `GdV01/V02QuestionParser`. Question wording = D; MatchText = D + the answers' requested types (F),
  because several qids share one D. Answers (`AnswerId`, bare qid = "(single answer)") are compared per shared
  qid with the same engine, wording = requested type (F), guidance (E, a blank E inherits the last E of the same
  display question) and requested explanations (I). Answers are skipped for a Conflict / NotComparable question
  and for a qid with a duplicated full xref.

## Input problems (as in GD validation)

- `Succeeded:false`: missing, invalid or unknown parameter (`KnownParameters`), missing or invalid input, missing/invalid structure file (a file of another
  questionnaire is named as such: `StructureRules.Peek`), schema asset error, missing sheet, a template without
  any id. Findings never fail the task.
- Header mismatch (per-year in-memory mediator; two files may describe the same version with different headers)
  → listed at the top of the report and as Error messages; the comparison still runs.
- Chapter/section name mismatch (`QuestionnaireStructure/StructureNameCheck`, whitespace-collapsed Ordinal; GD:
  the parser's section-header mismatches, an empty header row included) → the comparison stops (`Halted`), the report lists only the problems.
- Cells with two data-validation rules inside the sections of either template (`IIdentitySheet.SectionRows`, blank answer
  cells included) → one Warning each in the messages; the report doesn't list them. Not when the comparison stops.
- **Answers over several rows whose cells are not merged** (`UnmergedAnswerCells`, GD, RLQ and RLQ-ED; user decision
  2026-12-30 for GD question 37): only this year's template, only the columns with one cell per answer (previous answer,
  answer, material change, how-explanation, provided by: `IIdentitySheet.AnswerCellColumns`; explanations belong to single
  rows). One Warning per answer (`IdentitySheetContent.MultiRowAnswers`) names the columns; validation and inject read the
  first row only. Not when the comparison stops.
- Result messages: one count line (Warning when anything is flagged or unusable), "Report written to …".

## CLQ / RLQ structure files (`QuestionnaireStructure/`)

First CLQ/RLQ structure files; the format follows `gd-v0x.json`: `questionnaire`, `version`, `formatVersion` 1,
`sheetName`, `headerRow`, `columns` (role → `column`, `header`, optional `row`, `acceptedVariants`), `sections`
(`headerRow`, `firstDataRow`, `lastDataRow`, `expectedName`), CLQ also `chapters` (`row`, `expectedName`).
Strict (`ConfigLoader`): unknown roles/properties, a role of another version (`answerStability` v02,
`howExplanation` v02, Holding/EBOe roles `rlq-ed` only), duplicate letters and overlapping rows are rejected.
`ClqStructureLoader.Load(json, expectedVersion?)` / `RlqStructureLoader.Load(...)`; `RlqStructure.ToV01Config` /
`ToV02Config` map to the RLQ runtime configs (like `GdStructure`).

RLQ validation (`RiskLevelQuestionValidation_v01`/`_v02`) reads `rlq-v0x.json` too (see `rlq-validation`), and CLQ
validation (`ControlLevelQuestionValidation_v01`/`_v02`/`_v02_prev_v01`/`_v01_prev_v02`) reads `clq-v0x.json` (`ClqStructure.ToV01Config` / `ToV02Config`
plus the node's task settings, allowed answers included; see `clq-validation`). Both validations stop on a chapter or
section name mismatch, too (`SectionHeaderGate`, since 2026-12-28). The CLQ/RLQ diff and inject tasks still read their config + schema pairs.
`StructureFileLegacyParityTests` pin that the files state the same letters, rows, sheet and headers (string for
string). Chapter and section names are new facts, read from a real CLQ v02 and RLQ v01 sheet and
assumed equal for CLQ v01, RLQ v02 and ED. The headers name the reference year: for another year, use an
adjusted copy.

## Report (`Domain/Reporting/HtmlIdentityCheckReportData`, `Infrastructure/Reporting/HtmlIdentityCheckReportWriter`)

One writer for all three (own copy of the diff scaffold). Cards, a filter, tabs Flagged / Unchanged / New and
retired ids / Unusable ids; flagged entries show last year's wording(s) next to this year's with word-level
differences. Order (`IdentityReportBuilder`): conflicts, new ids with known wording, wording changes (lowest
similarity first), not comparable, new ids, unchanged. Summaries and notes are composed in the builder.

## Tests

Unit: `tests/ItrqTool.Tasks.Tests/IdentityCheck/` (engine; tasks over a mocked reader — parameters, files,
header gate, name stop, outcomes, cancellation, RLQ grouping, GD answers) and `…/QuestionnaireStructure/`
(loader rules, legacy parity, name check). Writer: `tests/ItrqTool.Infrastructure.Tests/HtmlIdentityCheckReportWriterTests`.
Integration (`tests/ItrqTool.Integration.Tests/IdentityCheck/`): `IdentityTemplateFixture` writes templates laid
out by the shipped structure files; exact-set perturbation tests for CLQ v02→v01, RLQ v01→v02, RLQ-ED v01→v02,
GD v01→v02 and GD v01→v01; end-to-end runs of the three trial workflows (workbooks staged under the test bin).
