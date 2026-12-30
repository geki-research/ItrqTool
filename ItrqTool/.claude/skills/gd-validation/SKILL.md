---
name: gd-validation
description: General Data (GD) validation tasks — GeneralDataValidation_v01 (GeneralDataValidationV01Task; all three workbooks v01, previous read with its own v01 structure file) and GeneralDataValidation_v02_prev_v01 (GeneralDataValidationV02PrevV01Task; v02 current response + v02 empty template, v01 previous response lifted into v02 shape by GdV01ToV02Lift). Multi-answer questions (qid:answerId[:explanationId] xrefs, per-answer anchor rows), GD-local parser/DV patcher/qid-join aligner (GdV01Aligner, GdV02Aligner — both match across years by XrefId only), the section-header gate (pre-align, halts) and identity gate, RunFromAlignedGated entry, the per-answer checks, the 19-id (v01, one of them retired) / 21-id (v02) finding catalogues, missing and added answers (GdAnswerStructureCheck), the changed auditor texts (QuestionTextAlteredCell, TextRow, one finding per cell), column M rules (HowExplanation required when MaterialChange is a configured trigger; trigger must be in L's template list), the structure files configs/gd-v01.json / gd-v02.json (GdStructure: sheet, header row, role → column letter + expected header, sections — structure only), the task-setting node parameters (deviationThreshold, materialChangeExplanationTriggers, severityOverrides — ValidationTaskSettings), file parameters (currentStructureFullFilename + previousStructureFullFilename in both tasks; same column roles, geometry may differ per year; GdMalformedKeyCheck addresses previous keys at the previous file's xref column), the in-memory structure gate (InMemoryWorksheetStructureMediator), the optional allowed-empty answers list (allowedEmptyAnswersFullFilename, AllowedEmptyAnswerList — answers whose H/L may be blank; shared with RLQ and CLQ validation), the optional consistency rules between numeric answers (consistencyRulesFullFilename, ConsistencyRuleList, ConsistencyExpression, ConsistencyRuleCheck; shared with RLQ validation; configs/gd-v0x-consistency-rules.json), trial workflows and the integration fixtures. Load when working on GD validation, its configs, parser, aligner, checks, the v01→v02 lift, or the GD trial scenarios.
---

# GD — General Data validation (v01, and v02 with a v01 previous year)

Both tasks validate a current-year General Data response against the empty auditor template
(within-year) and the previous-year response (cross-year), emitting a `ValidationReport` JSON consumed
by `FeedbackChecklistAssembler`. They run on the version-neutral `QuestionnaireValidation` core but own
their parser, DV patcher and aligner, and enter the pipeline at **`RunFromAlignedGated`**.

| | GD v01 | GD v02, previous v01 |
|---|---|---|
| TaskType | `GeneralDataValidation_v01` | `GeneralDataValidation_v02_prev_v01` |
| Class | `Tasks/GeneralDataValidationV01Task` | `Tasks/GeneralDataValidationV02PrevV01Task` |
| Workbooks | current, template, previous: v01 | current, template: **v02**; previous: **v01** |
| Structure files | `currentStructureFullFilename` → `configs/gd-v01.json` + `previousStructureFullFilename` → the previous year's v01 file (may be the same file) | `currentStructureFullFilename` → `configs/gd-v02.json` + `previousStructureFullFilename` → `configs/gd-v01.json` |
| Task settings (node parameters) | `deviationThreshold`, `deviationMinimumValue`, `severityOverrides` | `deviationThreshold`, `deviationMinimumValue`, `materialChangeExplanationTriggers`, `severityOverrides` |
| Optional rules | `consistencyRulesFullFilename` (version `v01`) | `consistencyRulesFullFilename` (version `v02`) |
| Optional list | `allowedEmptyAnswersFullFilename` (version `v01`) | `allowedEmptyAnswersFullFilename` (version `v02` — mirrors the current structure) |
| Structure gate | (gd,v01) ×2 (current file) + (gd,v01) for previous (previous file) | (gd,v02) ×2 + (gd,v01) for previous |
| Cross-year match | **qid only**: Agree / Neither | **qid only**: Agree / Neither |
| Catalogue | 17 ids (16 emitted, 1 retired: text-diverged) | 19 ids |
| Trial workflow | `workflows/gd-v01-validation-trial.json` | `workflows/gd-v02-prev-v01-validation-trial.json` |

Inputs `currentResponse` / `emptyTemplate` / `previousResponse`; output `report`. `Succeeded:false`
only for missing/invalid parameters, missing inputs/files, an invalid structure file, a schema asset error or an unexpected
exception (e.g. a missing sheet). Findings — including Fatal and halts — are data; the task succeeds.
Both versions are VCP-frozen once shipped (CLAUDE.md "Version contract permanence").

## Sheet model and columns

A GD **question has N answers**. The xref cell holds `qid[:answerId[:explanationId]]`; rows with the
same qid form one question (rows need not be contiguous), rows with the same (qid, answerId) one answer.
The **answer's first row is its anchor**: G/H/L/(M)/ProvidedBy are read there; I/J/K are read per row
into `Explanations`. C/D are a running display block reset at each section header. Blank, >3-segment or
blank-segment xrefs are **Malformed** (row skipped); the same full xref on two rows is **Duplicate**
(both rows flagged).

| Role | v01 | v02 |
|---|---|---|
| number / text / guidance / requested type | C / D / E / F | same |
| previous answer / answer | G / H | same |
| requested / previous / current explanation | I / J / K | same |
| material change | L | L |
| how-explanation (new) | — | **M** |
| provided-by | O | **P** |
| xref | Q | **R** |

v02 inserted M, so every v01 column from M onward moved one to the right; **rows are unchanged**.
## Structure file and task settings

**Structure lives in one file per GD version; task settings live on the workflow node.**

`configs/gd-v01.json` / `configs/gd-v02.json` (`GeneralData/GdStructure`, loaded strictly by
`GdStructureLoader.Load(json, expectedVersion)`) state every worksheet fact once — nothing else:

```json
{ "questionnaire": "gd", "version": "v02", "formatVersion": 1,
  "sheetName": "General Data", "headerRow": 2,
  "columns": { "answer": { "column": "H", "header": "↓ Answers ↓" }, "xrefId": { "column": "R", "header": "Erste Group Internal ID" }, … },
  "sections": [ { "headerRow": 10, "firstDataRow": 11, "lastDataRow": 43, "expectedName": "Staff", "materialChangeRequired": true }, … ] }
```

- Roles: questionNumber, text, guidance, requestedType, previousAnswer, answer, requestedExplanation,
  previousExplanation, currentExplanation, materialChange, **howExplanation (v02 only — rejected in v01)**,
  providedBy, xrefId. Each carries `column` + `header` (the row-2 text the structure gate expects; `""` for a
  blank cell) and optional `acceptedVariants`. Unknown roles/properties are rejected.
- `questionnaire` must be `gd` and `version` the version the task expects (exact), `formatVersion` 1.
- Sections are `GdSectionSpec` (5 in production; "Entities in scope/contact details" is the only one
  without the L requirement). Section and sheet rules are the ones `GdV01Config`/`GdV02Config.Validate()`
  always applied.
- The file maps to the unchanged runtime types: `ToV01Config` / `ToV02Config` (+ task settings) and
  `ToWorksheetSchema()` (columns ordered by column index). `GdStructureLegacyParityTests` pin that the
  production files equal the legacy config + schema pair, string for string.

Task settings (`QuestionnaireValidation/Config/ValidationTaskSettings`, shared with RLQ), all strings on the node's `parameters`:
`deviationThreshold` (required; invariant decimal, finite, ≥ 0), `deviationMinimumValue` (optional, default 0;
invariant decimal, finite, ≥ 0: the deviation is checked only when `max(|cur|, |prev|)` ≥ the minimum — the
`minimumValue` of `GdAnswerDeviationCell` / `GdV02AnswerDeviationCell`), `materialChangeExplanationTriggers`
(v02 only and required there; `;`-separated, e.g. `"Yes"`), `severityOverrides` (optional;
`"id=Severity;id=Severity"`, Severity = `FindingEvaluation` name). All problems are reported in one
`Invalid task parameter(s): …` error; unknown override ids still fail inside the pipeline.
Optional `requestedDataNotApplicable` (default `N/A`): `RequestedData` of findings not about one answer
(section-header gate, malformed key, worksheet structure, v02 trigger-not-in-DV-list). Answer findings carry the
answer's requested type (F, `GdAnswer.RequestedType` / `GdV02Answer.RequestedType`, read at the anchor row);
explanation-incomplete findings carry F and the row's requested explanation (I) on two lines. See the
`RequestedData` convention in `clq-validation-v02`.

## Allowed-empty answers (optional)

Some answers may legitimately stay blank (e.g. computed from other responses). The optional parameter
`allowedEmptyAnswersFullFilename` names an `AllowedEmptyAnswerList` file (`QuestionnaireValidation/Config/`,
shared with the RLQ and CLQ validators — see `rlq-validation`, `clq-validation`; resolved like the
structure files):

```json
{ "questionnaire": "gd", "version": "v02",
  "allowedEmptyAnswers": [ { "answer": "G-ST-05:A-02", "reason": "sum of A-01 and A-03" },
                           { "answer": "G-OV-03" } ] }
```

- `questionnaire`/`version` must mirror the structure file the **current** response is checked against
  (v01 task → `v01`; v02 task → the current structure, `v02`); the list affects current-response checks only.
- `answer` = `qid:answerId`, or the bare `qid` of a single-answer question (a bare qid does NOT cover
  `qid:A-01`); 1–2 non-blank segments, no duplicates; `reason` optional. Strict load, all errors collected.
- Effect: for a listed answer, the required-input checks for **H** (`input-cell.answer.missing`) and **L**
  (`input-cell.material-change.missing`) report nothing when the cell is blank (`GdAnswerRequiredInputCell` /
  `GdV02AnswerRequiredInputCell`, `allowedEmptyAnswers` set passed by `GdV0xProfile.Build`). While **H** is
  blank, the answer's requested explanations (**K**, `input-cell.explanation.incomplete`) are not required
  either (`AllowedEmptyAnswerList.IsAllowedBlank`, applied in the profiles; the core check is unchanged). Once H
  is filled, they are. v02's M-required-by-L check is not exempted. No new finding id; a filled listed answer is
  validated as usual.
- Every listed answer must be an answer of the parsed empty template, else `Succeeded:false`
  ("Allowed-empty answers file error (…): not in the empty template: …"). The check is skipped when the
  run can't trust the template (structure-gate mismatch, section-header halt, malformed template keys).
- Parameter absent → identical to the shipped behaviour.

**Why the v01 task has two structure files.** All three v01 workbooks share the column roles, but the
auditor's v01 template may change between years: section rows shift, section names and row-2 headers change
(typo fixes, dates), questions and answers are added or removed, even column positions move. The previous
response is therefore gated, parsed and DV-patched with `previousStructureFullFilename`; current and template
use `currentStructureFullFilename`. Both load as `v01`, which already guarantees the same role set (every v01
role required, `howExplanation` rejected); letters, headers, sections and sheet name may differ. Matching
across years is geometry-free (qid join, answers by AnswerId), so nothing else changes. Naming one file twice
is exactly the single-structure behaviour. Both files share the SchemaRef gd/v01, so the task runs the gate
through two in-memory mediators (current + template, then previous: same finding order as one gate).
Read with the current file instead, a shifted previous section stops the run at its header
(`GdV01PreviousStructurePerturbationTests` pins both).

**Legacy:** `configs/gd-v0x-validation-config.json` and `schemas/gd-v0x.structure.json` are no longer read
by GD validation; GD inject still reads them (see `inject-tasks`) until it migrates.

## Consistency rules (optional)

Semantic checks between numeric answers of the CURRENT response (PO decisions 2026-12-21; GD and RLQ, all five tasks).
The optional parameter `consistencyRulesFullFilename` (`ConsistencyRuleParameter`; resolved like the structure files)
names a `ConsistencyRuleList` file; without it nothing changes (no check, no new finding ids: catalogues stay 19 / 21
and 16 / 19). Shipped files: `configs/{gd,rlq}-{v01,v02}-consistency-rules.json` (33 GD / 15 RLQ rules, drafted from a real
v01 sheet and reviewed by the user; v02 = v01 except the version), named by no workflow.

```json
{ "questionnaire": "gd", "version": "v02", "comment": "for the maintainer",
  "rules": [
    { "left": "[G-FI-04-01:A-01]", "relation": "=", "right": "[G-FI-04-02:A-01] + [G-FI-04-02:A-02]",
      "tolerance": 0.005, "severity": "Error", "reason": "shown in the check result", "comment": "H62 / H63 + H64" } ] }
```

- `questionnaire`/`version` mirror the CURRENT structure file. Strict load, every problem reported with rule and position.
- `left`/`right` (`ConsistencyExpression`): an answer or a calculation. Ids in square brackets (they contain hyphens;
  keys as in the allowed-empty list: GD `qid:answerId`, RLQ the bare XrefId), numbers with a decimal point,
  `+ - * /`, parentheses, leading minus.
- `relation`: `>=`, `<=`, `=`, `!=`, `bothZeroOrNeither`. `tolerance` (default 0.005, ≥ 0): sides that differ by no more
  count as equal (meets `=`/`>=`/`<=`, violates `!=`; for `bothZeroOrNeither` a side that close to 0 is 0).
- `severity` (optional): the rule's own, else `severityOverrides`, else Error. `reason` ends the check result; `comment`
  (rule or file) is shown nowhere.
- Every used id must be a WholeNumber/Decimal answer of the empty template, else `Succeeded:false` ("Consistency rules
  file error (…): not in the empty template: …"). Skipped, like the allowed-empty check, when the template can't be trusted.
- `ConsistencyRuleCheck<T>` (core `Checks/`), last extension of the four profiles; numbers native-first, else invariant
  text without thousands separators. A rule is skipped when one of its answers is blank, not a number or not in the
  response (those have their own findings, or may be blank).

| id | Default | When |
|---|---|---|
| `sanity.consistency-rule.violated` | Error | `>=`, `<=`, `=`, `!=` not met |
| `sanity.consistency-rule.zero-mismatch` | Error | `bothZeroOrNeither` not met |
| `sanity.consistency-rule.not-evaluable` | Information | a calculation divides by zero (the rule's own severity does not apply) |

All `SanityCheck`, at most one finding per rule. Cell addresses, question numbers and providers of all answers are joined
with `; ` in order of appearance (equal ones once, blanks left out); question text `Relation between several answers (see
check result)`; RequestedData = not applicable. Message: `H49 (50) + H50 (20) = 70 must be greater than or equal to H55
(60) + H57 (30) = 90. Reason: …`.

Tests: `ConsistencyExpressionTests`, `ConsistencyRuleListTests`, `ConsistencyRuleCheckTests` (Tasks);
`ConsistencyRules/ConsistencyRulesTaskTests` (Integration: all five tasks, and the shipped v01 files against the auditor
template `templates/ITRQ_RefYear2025_CustomFormat_Template.xlsx` (a v01-layout workbook), which is not in git: copy it into `templates/` of a worktree). The v02 ids are unverified: no v02 template here.

## Pipeline (task body)

1. Read the task settings, then load the structure files. The previous file supplies only the
   previous response's geometry (its config gets threshold 0 and no overrides); the settings govern the findings.
2. `StructureGate.VerifyAll` per file through an `InMemoryWorksheetStructureMediator` holding the
   schemas built from the structure files (no `schemas/` file is read; same strategy and finding text as
   the schema-file mediator). AssetError → `Succeeded:false`; Mismatch → Fatal
   `structure.unexpected-worksheet-structure` prepended to the report (not in the catalogue).
3. Parse each file with its own version's parser and layout.
4. **Section-header gate** (`GdSectionHeaderGate.Verify`, list overload in v02; emits through the shared
   `SectionHeaderGate`): a declared header whose column-D text ≠ ExpectedName in ANY workbook, a completely empty header
   row included (user decision 2026-12-28; before, only a row with some content was checked) → Fatal `structure.section-header-mismatch` per mismatch,
   report `Halted=true`, nothing else runs.
5. DV patch per answer (H and L: DV fields, inline List values, H native value; range-ref / named-range
   Lists resolved, not for the previous response): `GdDvPatcher` (v01) / `GdV02DvPatcher` (v02). The v02 task patches the v01 previous
   with the v01 patcher, then **lifts** it (`GdV01ToV02Lift`: lossless, HowExplanation = null).
6. Align (`GdV01Aligner` / `GdV02Aligner`), then `RunFromAlignedGated`: the **identity gate**
   (`structure.xrefid-empty-or-duplicated`, Fatal) halts on any malformed key in any workbook; otherwise
   the extensions run in profile order.

## Findings

Common to both (ids from `GdV01Profile` / `GdV02Profile`; cells use the answer anchor row):

| id | Default | Check | Cell |
|---|---|---|---|
| `structure.section-header-mismatch` (pre-align gate, halts) | Fatal | Structure | `D{headerRow}` |
| `structure.xrefid-empty-or-duplicated` (identity gate, halts) | Fatal | Structure | xref column of that workbook of its own structure file (v02 task: R current/template, **Q previous**; v01 task: each file's xrefId letter — `GeneralData/GdMalformedKeyCheck<T>`, identical to the core check when the columns are equal) |
| `input-cell.answer.missing` | Error | MissingResponse | `H`, all sections |
| `input-cell.material-change.missing` | Error | MissingResponse | `L`, MaterialChangeRequired sections only |
| `input-cell.answer.not-conformant` / `.dv-vocabulary-unresolvable` | Error | InputConformance | `H` (native value used for numbers and dates — H118 `G-EN-12:A-01` is a Date DV ≥ 2000-01-01, and the reader renders a date in the machine's culture, e.g. de-AT `30.06.2025 00:00:00`, which the invariant text parse rejects; `GdV01DateAnswerLocalePerturbationTests`) |
| `input-cell.material-change.not-conformant` / `.dv-vocabulary-unresolvable` | Error | InputConformance | `L` |
| `constraint.answer-dv.validation-rule-changed` / `constraint.material-change-dv.validation-rule-changed` | Error | FrozenConstraint | `H` / `L` (current vs template DV, answers paired by AnswerId) |
| `cross-year.answer-deviation` | Information | Deviation | `H` (template-joined + Agree only; WholeNumber/Decimal; previous ≠ 0; relative ≥ DeviationThreshold; max(|cur|, |prev|) ≥ DeviationMinimumValue; native-first per side; arithmetic: `AnswerDeviation`, see `rlq-validation`) |
| `input-cell.explanation.incomplete` | Error | MissingResponse | `K{row}` (I present in the TEMPLATE's row, K blank, see `rlq-validation`; not for an allowed-empty answer whose H is blank) |
| `structure.question-removed` / `-added` / `-row-shifted` | Error | Structure | xref column |
| `structure.answer-removed` / `-added` | Error | Structure | xref column (removed: the template's row); an answer only one of the two workbooks has, for questions both have (`GeneralData/GdAnswerStructureCheck<T>`) |
| `static-cell.reference-text-altered` | Warning | FrozenValue | the changed cell: question text `D`, question number `C`, guidance `E`, requested format `F`, requested explanation `I` (core `QuestionTextAlteredCell<T>`) |

The `…dv-vocabulary-unresolvable` message names the response, whose own rule is read (until 2026-12-30 the empty template).
**Answers over several rows:** only the anchor row's G/H/L/M/P are read. If the template doesn't merge them (question 37,
`G-EN-11:A-01`), an entry in the second row is not seen; that is a flaw of the template, which the identity check reports
before validation (user decision 2026-12-30).

Messages: `input-cell.answer.missing` says `Missing data.`; `input-cell.material-change.missing` says
`Material change of definition: No answer provided.` (`InputCellMessages.MaterialChangeMissing`, shared with RLQ, since 2026-12-17). `…not-conformant` checks the value against the **response's own** DV
rule (each workbook is DV-patched from itself; a changed rule is the separate `validation-rule-changed` finding) and
names that rule; when the template's rule differs it shows both — `Expected (template): … Actual (response): …`.
`validation-rule-changed` always shows both, readable but with lists unresolved (it compares the raw rule), and
falls back to the raw fields when both read the same. Both messages: `QuestionnaireValidation/Messages/DvRuleMessages`.
`cross-year.answer-deviation` (PO decision 2026-12-17: Information by default, was Warning; message from
`QuestionnaireValidation/Messages/DeviationMessages`, shared with RLQ): `The value in cell H11 (3.75) indicates a
significant relative change compared to the previous value (2.5). The question 'material change of definition' is
answered with 'Yes'.` The second sentence quotes the answer's L and appears only in sections where L is required
(`materialChangeQuestionGate` = `SectionsIn(materialChangeSections)`); a blank L gives `… is not answered.`

`static-cell.reference-text-altered` (user decision 2026-12-21; until then an edited question text was not reported):
message and comparison as in RLQ (`rlq-validation`). A text cell may cover several qids (11 of 45 in the production v01 sheet), so
there is **one finding per text cell**, at its first affected question. The parsers carry the text above down to rows
without one; `TextRow` (row of the cell the text came from, null = none) tells an emptied cell (`(empty)`, question named
by the template's text) from a shared text.

The other auditor texts (user decision 2026-12-28) are compared row by row, paired by the full XrefId, one finding per
changed cell; see "All auditor texts" in `rlq-validation`. The rows of a missing or added answer are not compared.

**Missing and added answers** (user decision 2026-12-28; not reported before, and the answer not checked at all): e.g. a row
inserted in the last section pushes its last answer below the section, or an answer id was changed.
`Template answer (identity key 'G-ST-01:A-02', template row 12) is absent from the response.` /
`Response answer (identity key '…', row 12) is absent from the empty template.` A missing or added question is still one
`question-removed` / `question-added` finding.

**Cross-year matching — XrefId only, both tasks** (PO decision 2026-12-21, shipped v01 included; v01 matched by key
and wording until then): a question whose qid the previous year has is `Agree` whatever its wording, so the deviation
check runs. `cross-year.same-xrefid-text-diverged` no longer occurs; v01 keeps the id in its catalogue
(`GdV01Profile.RetiredTextDiverged`) so a workflow whose `severityOverrides` names it still runs.

v02 only (mirrors RLQ-v02 Rules 1/2):

| id | Default | Check | Cell |
|---|---|---|---|
| `input-cell.material-change-explanation.conditionally-required-missing` | Error | ConditionalRequirement | `M` — L (trimmed, Ordinal) in the triggers and M blank; per answer (`GdV02AnswerConditionalRequirementCell`) |
| `config.material-change-explanation.trigger-not-in-dv-list` | Fatal | ConfigConsistency | `L` — a trigger missing from L's template list |
| `config.material-change-explanation.dv-list-unresolvable` | Fatal | ConfigConsistency | `L` — template-aligned questions exist but no L list resolves in any of them within an L-required section (silent when nothing is template-aligned) |

**Not reported (by design):** answers added or removed since LAST YEAR (BLG-0033, decided: template changes between years are the
diff tasks' job; validation checks the CURRENT response and compares a question/answer with the previous response
only when the previous response has it); wording changes between years (matching is by XrefId only).

## Tests and trials

- Unit: `tests/ItrqTool.Tasks.Tests/GeneralDataValidationV01/`, `…/GeneralDataValidationV02/`
  (forks, lift, aligner, M rule, malformed-key check, profile catalogue = exact 21 ids, task tests for both
  tasks, allowed-empty required-input tests; v01 task: previous read with its own structure file — other
  letters/rows/headers, malformed previous key at the previous xref column, missing role rejected) and
  `…/GeneralData/` (structure loader + mapping, task settings, legacy parity,
  `GdMalformedKeyCheckTests` incl. parity with the core check for v01 and v02); the allowed-empty list itself in
  `…/QuestionnaireValidation/AllowedEmptyAnswerListTests`.
- Previous structure exact-set (integration): `GdV01/GdV01PreviousStructurePerturbationTests` — previous
  with G-ST one row lower and a changed xrefId header: own file → exactly the H11 deviation; current file
  for both → the Fatal gate finding and the header stop, no deviation.
- Shared harness for edited trios of every stack: `ValidationTasks/ValidationTrio` (integration), used by
  `GdAnswerStructureTests`, `AuditorTextTests`, `SectionHeaderStopTests`, `UnreadableListTests`, `QuestionRowTests`.
- Allowed-empty exact-set (integration): `GdV02PrevV01/GdAllowedEmptyAnswersPerturbationTests` — both
  tasks, Q1 and Q2:A-02 listed: blank H4/H11/H12/L12 → only H11; blank H4/K4/H11/K11 → H11 + K11; blank K4
  with H4 filled → K4.
- Gate parity (integration): `WorksheetStructure/GdStructureGateParityTests` — the structure-file gate and
  the legacy schema-file gate give identical results on real workbooks.
- Integration (exact-set, `GdV01Assert.Exactly`): `tests/ItrqTool.Integration.Tests/GdV01/` and
  `…/GdV02PrevV01/`. **v02 fixtures are derived** from the v01 fixture writers by inserting a column
  before M, re-stamping the v02 header and filling M where L = "Yes" (`GdV02PrevV01BaselineFactory`);
  the previous file stays the v01 baseline. Remember the fixture trap: a current answer with L = "Yes"
  needs M, or Rule 1 fires.
- End-to-end: `GdV01EndToEndWorkflowTests`, `GdV02PrevV01EndToEndWorkflowTests` stage the trial
  workbooks and synthetic structure files (`gd-v01-validation-trial-structure.json`,
  `gd-v02-validation-trial-structure.json` = the production files with the 2 fixture sections, built by
  `GdStructureTestJson`) under the test `bin` — they are not committed — and copy artifacts to `trial-output/`.

## Adding versions

An auditor column change inside a version's within-year inputs follows the `auditor-change-runbook`
skill by analogy (GD uses per-answer forks of the core primitives, e.g. `GdV02AnswerRequiredInputCell`). A v02-previous variant (all three files v02) is a new task (`GeneralDataValidation_v02`); reuse
`GdV02Profile.Build(config, config.XrefIdColumn)` and `GdV02Aligner`, and do not change
`GeneralDataValidation_v02_prev_v01`'s contract.
