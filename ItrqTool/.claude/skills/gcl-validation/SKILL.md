---
name: gcl-validation
description: GCL validation tasks — GrossCostsLossesValidation_v01 (GrossCostsLossesValidationV01Task) and GrossCostsLossesValidation_v02 (GrossCostsLossesValidationV02Task; configs/gcl-v02.json, GclV02Profile, 37 ids — split incident reference D/E, gross costs F, recoveries G, submitting entity code H, affected entity LEI I, totals at configured cells E7/F7, GclDuplicateIncidentEntityCheck reference+LEI pair, GclLeiFormatCheck ISO 17442 Warning; both tasks run GclValidationRunner) for the "Gross costs and losses" sheet. A table-shaped sheet, not a question list — header-block fields (C3 reference year, C4 accounting/calendar year List DV, C5 reference period List DV, C6 comments not checked), totals row 7 (E7/F7, must equal the sum of the used incident rows), incident table rows 10–1090 (B pre-numbered 1..1081, C final-report date Date DV, D incident reference, E gross costs, F recoveries). The structure file configs/gcl-v01.json (GclStructure / GclStructureLoader — sheet, title, fields, totals, table rows + columns; one file per reference year), the parameters (structureFullFilename only — NO previous response, no cross-year checks; severityOverrides, requestedDataNotApplicable), the placeholder rule (text starting with < or ending with > counts as missing), GclReader (one blank-safe ReadCells per workbook + ReadRows for rows below the table), the label gate (structure.label-mismatch, halts), GclAligner (row key, current ↔ template only), GclScoped (runs core DvConformanceCell / FrozenConstraintCell on one row kind), the GCL checks (GclRequiredCell, GclNumberCell, GclTotalSumCheck, GclDuplicateReferenceCheck, GclIncidentNumberFrozenCheck, GclRowGapCheck, GclRowOutsideTableCheck), the 33-id catalogue, the C5 double-DV template defect, the trial workflows and the GclV01/GclV02 integration fixtures. Load when working on GCL validation, its structure file, reader, checks or trial.
---

# GCL — Gross costs and losses validation (v01, v02)

v01 is described first; **"v02" at the end** lists what the v02 layout changes. A version names a sheet layout, never a
template or reference period (user decision 2026-12-22). Both tasks are
thin: `GclValidationRunner` (moved unchanged from the v01 task, 2026-12-22) runs the pipeline below with the
version's structure file and profile.

`GrossCostsLossesValidation_v01` (`Tasks/GrossCostsLossesValidationV01Task`, code in
`GrossCostsLossesValidation/`) validates the current-year "Gross costs and losses" sheet against the empty
auditor template, emitting a `ValidationReport` for the `FeedbackChecklistAssembler`. Second small-sheet
validator after RLE; built in RLE's shape but self-contained (duplicate-and-defer, user decision 2026-12-18:
the sheets share little beyond the gate wiring). `isa-validation` copies GCL's table pieces; extract them
when Entities in scope (the third table sheet) arrives. Decisions below are the user's, 2026-12-18.

Inputs `currentResponse` / `emptyTemplate` (**no previous response**: the incidents belong to one reference
year, so there is no cross-year check); output `report`. `Succeeded:false` only for missing/invalid
parameters, missing inputs/files, an invalid structure file, a schema asset error or an unexpected exception
(e.g. a missing sheet). Findings — including Fatal and halts — are data.

## Sheet model (v01 layout)

- B2:F2 title (merged). Labels in B, values in C: C3 reference year (no DV), C4 accounting vs calendar year
  (List `"Calendar year, Accounting year"`), C5 reference period (List, see the defect below), B6/C6
  comments (label gated, value not checked).
- Row 7: D7 label "Total for the reference year"; E7 total gross costs, F7 total recoveries (typed inputs, no
  formulas, format 0.00).
- Table: headers B9:F9; rows 10–1090; B numbered 1..1081 by the template; C date of the final incident report
  (Date DV `> 1` on C10:C1090); D incident reference; E gross costs, F recoveries (1000s of units, no DV).
- The template ships **placeholders** in C3–C5 and E7/F7 (`< Reference year >`, `< Total recoveries > `, …).

**Template defect (C5):** C5 carries two overlapping List DVs. The first (in file order) is
`Jan-Dec … Jul-Jun, Auf-Jul, Sep-Aug … Dec-Nov` (typo `Auf-Jul`); the second has `Aug-Jul` but ends `Dec-Jan`.
Excel enforces only the first (user checked: `Aug-Jul` is rejected), and `ClosedXmlExcelStructureReader`
also returns the first (probe 2026-12-18). The task applies the standard rule (template DV as read) and does
NOT handle the flaw: `Auf-Jul` conforms, `Aug-Jul` is not conformant. For the auditor to fix. Until then every run gives
one Warning about the empty template in its messages (not in the report). Since 2026-12-29 the injects keep the first rule
when they save; an output written before has only the second one, so its C5 is reported as a changed rule. Pinned by
`GclV01PerturbationTests.ReferencePeriod_AcceptsTheTemplatesSpelling_AndRejectsTheCorrectOne`.

## Structure file

`configs/gcl-v01.json` (`GclStructure`, loaded strictly by `GclStructureLoader.Load(json, "v01")`):

```json
{ "questionnaire": "gcl", "version": "v01", "formatVersion": 1, "sheetName": "Gross costs and losses",
  "title": { "column": "B", "row": 2, "text": "Gross costs and losses and financial recoveries …" },
  "fields": { "labelColumn": "B", "valueColumn": "C",
              "referenceYear": { "row": 3, "label": "Reference year (e.g. 2025)" }, "yearType": {…}, "referencePeriod": {…}, "comments": {…} },
  "totals": { "row": 7, "labelColumn": "D", "label": "Total for the reference year" },
  "table": { "headerRow": 9, "firstRow": 10, "lastRow": 1090,
             "columns": { "number": { "column": "B", "header": "Number of incident" }, "submissionDate": {…}, "incidentReference": {…}, "grossCosts": {…}, "recoveries": {…} } } }
```

- All parts required; unknown properties/roles rejected. Labels non-blank, untrimmed-free. Title, field and
  totals rows unique and above `table.headerRow`; firstRow > headerRow; lastRow ≥ firstRow; table letters
  distinct; label and value columns differ. Totals sit in the table's grossCosts/recoveries columns.
- `ToWorksheetSchema()`: the title cell (own row) + the five table headers on headerRow → structure gate via
  `InMemoryWorksheetStructureMediator` (no `schemas/` file). Labels go to the label gate instead.
- Per reference year by convention (like RLE), although the texts name no year.

Node parameters: `structureFullFilename` (required), optional `severityOverrides` (`id=Severity;…`, ids
checked against the catalogue **before** any workbook is read), optional `requestedDataNotApplicable`
(default `N/A`; no requested-type column, so every finding carries it).

## Pipeline (task body)

1. Parameters → files exist → structure file → profile → override ids checked.
2. Structure gate (title + table headers), current then template. Mismatch → Fatal
   `structure.unexpected-worksheet-structure` prepended (not in the catalogue), the run continues;
   AssetError → `Succeeded:false`.
3. `GclReader.Read` per workbook: ONE `ReadCells` for the labels (B3–B6, D7), the values (C3–C5, E7, F7) and the
   table columns as ranges (`B10:B1090`, …); List DVs parsed inline / resolved by `DvRangeRefResolver` for the
   field values and the submission date only, each distinct source read once (2026-12-28; before, once per row: minutes for
   a full table). Current only: `ReadRows` lists populated rows below lastRow. Rows: three `Field`, one `Totals`, one `Incident` per
   table row (`IsUsed` = any of C–F has text; a placeholder counts as content). Keys `C3`/`C4`/`C5`/`totals`/`row-{n}`.
4. **Label gate** (`GclLabelGate`): a label cell (trimmed, Ordinal) ≠ configured label — an empty cell counts —
   in either workbook → Fatal `structure.label-mismatch`, report `Halted=true`, nothing else runs.
5. `GclAligner.Align`: current ↔ template by key (`JoinedByXrefId`), CrossYear always `Neither`.
6. `ValidationPipeline.RunFromAlignedGated` with `GclV01Profile`, then `GclRowOutsideTableCheck.Emit` appended.

**Placeholder rule:** `GclCell.IsPlaceholder` — trimmed text starts with `<` **or** ends with `>`.
`GclCell.Value` is null for a placeholder, so every presence/conformance/number check treats it as missing;
the `…missing` message names it. `0` is a value, never missing.

`GclScoped` wraps each check: it sees only the rows of one kind/role, with QuestionText set to the column's
table header (incidents) or `"<totals label>: <column header>"` (totals). Fields keep their label.

## Findings (catalogue: 33 ids, all RequestedData = the N/A parameter)

| id | Default | Check | Cell |
|---|---|---|---|
| `structure.label-mismatch` (gate, halts) | Fatal | Structure | B3–B6, D7 |
| `input-cell.reference-year.missing` | Error | MissingResponse | C3 |
| `input-cell.{year-type,reference-period}.missing` / `.not-conformant` / `.dv-vocabulary-unresolvable` | Error | Missing / InputConformance | C4, C5 (vs template DV) |
| `constraint.{year-type,reference-period}.validation-rule-changed` | Error | FrozenConstraint | C4, C5 |
| `input-cell.{total-gross-costs,total-recoveries}.missing` / `.not-numeric` / `.negative` | Error | Missing / SanityCheck | E7, F7 |
| `sanity.{total-gross-costs,total-recoveries}.sum-mismatch` | Error | SanityCheck | E7, F7 — \|total − Σ used rows\| > 0.005 (computed in `decimal`: exactly 0.005 is no finding); skipped when the total or any used amount is missing / not a number |
| `frozen-value.incident-number.changed` | Error | FrozenValue | B{n} ≠ template (every table row); neighbouring rows are ONE finding (`B20:B1090`), see below |
| `structure.incident-row-gap` | Warning | Structure | B{n} of a used row after empty table row(s), incl. empty rows at the top |
| `constraint.submission-date.validation-rule-changed` | Error | FrozenConstraint | C{n} (every table row) |
| `input-cell.submission-date.missing` / `.not-conformant` / `.dv-vocabulary-unresolvable` | Error | Missing / InputConformance | C{n} of a used row (native date) |
| `input-cell.incident-reference.missing` / `.duplicate` | Error | Missing / SanityCheck | D{n}; duplicate = trimmed, case-insensitive, at every later row |
| `input-cell.{gross-costs,recoveries}.missing` / `.not-numeric` / `.negative` | Error | Missing / SanityCheck | E{n}, F{n} of a used row |
| `structure.row-outside-table` | Warning | Structure | the populated cells of a row below lastRow (current only) |

Numbers are the cell's native double; text that looks like a number (`120,5`) is `not-numeric`. Messages:
`Missing data.` / `Missing data: the placeholder '…' was not replaced.`; not-conformant and rule-changed via
`DvRuleMessages` (template rule named); sum: `Total at E7 (x) does not equal the sum of the incident rows
E10:E1090 (y).`; label gate with `Expected:` / `Actual:` lines (`WhitespaceGlyphs`). Report order: profile order
(fields, totals, incident checks), then rows below the table; structure-gate findings first.

**Changed incident numbers** (`GclIncidentNumberFrozenCheck`, user decision 2026-12-29; until then one Error per row, over
1,000 for one deleted table row): neighbouring changed rows are one finding with the address range and `first–last` expected
number as question number. The message describes up to 5 runs of rows that are empty or off by the same number
(`B20:B1089: each number is 1 higher; B1090: empty. A table row was probably deleted.`), if one has at least 3 rows; else it
lists the first 10 (`B100: 120 instead of 91; …; and 20 more`). A single changed row keeps its own message
(`Incident number at B20 differs from the template. …`).

Not checked (user decision): C6 comments, the reference-year value (any non-placeholder value passes),
recoveries ≤ gross costs, the date against the reference period, anything cross-year.

## Tests and trials

- Unit (`tests/ItrqTool.Tasks.Tests/GrossCostsLossesValidation/`): loader rejections, production asset
  (`configs/gcl-v01.json`: rows/labels/headers, lastRow 1090), reader (one ReadCells call, placeholders,
  used rows, labels, rows below, range-ref list), `GclChecksTests` (exact catalogue + exact sets through the
  profile over in-memory rows), task tests (parameters, inputs, files, overrides, gates, halt, rows below,
  cancellation). `GclTestData` builds a four-row table (10–13).
- Integration (`tests/ItrqTool.Integration.Tests/GclV01/`): `GclV01Fixture` writes v01-layout workbooks from
  the PRODUCTION structure file (template with placeholders; clean response with three incidents, totals
  160.75 / 25). `GclV01PerturbationTests` (exact sets): placeholders, blank/non-numeric/negative/zero
  amounts, sum mismatch, duplicate, gap, renumbered B, changed date DV + text date, C4 outside list, C5
  `Auf-Jul` vs `Aug-Jul`, row 1091, label change (halt), header change (gate, continues), empty table, and
  the auditor's `templates/ITRQ_RefYear2025_CustomFormat_Template.xlsx` (gitignored, kept locally — copy it
  into a worktree) run against itself (gates pass, exactly the five placeholders).
- End-to-end: `GclV01EndToEndWorkflowTests` runs `workflows/gcl-v01-validation-trial.json`, staging the
  workbooks and `configs/gcl-v01-validation-trial-structure.json` (a copy of the production file) under the
  test `bin` — not committed.
- A run reads ~5,400 cells per workbook; about 1–2 s per workbook pair in the integration tests.

## v02 — `GrossCostsLossesValidation_v02`

`GrossCostsLossesValidationV02Task`, structure file `configs/gcl-v02.json` (loaded with `"v02"`), profile
`GclV02Profile`. Same parameters, inputs, gates, placeholder rule, reader, aligner and runner as v01.
User decisions 2026-12-22.

| | v01 | v02 |
|---|---|---|
| Title | B2 (merged B2:F2) | B2 (merged B2:I2), same text |
| C5 label | `… (e.g Jan-Dec …)` | `… (e.g. Jan-Dec …)` — a v01 workbook halts on B5 |
| Totals | E7/F7 above their columns | **E7/F7 kept, the amount columns moved to F/G** |
| D / E | reference / gross costs | financial entity's incident reference (field 2.1) / competent authority's (field 3.1) |
| F / G | recoveries / — | gross costs / recoveries |
| H / I | — | submitting entity's identification code (field 1.3) / affected entity's LEI (field 1.6) |

Fields, C4/C5 DVs (incl. the C5 `Auf-Jul` defect, handled as in v01), the table rows 10–1090, B numbering and
the C Date DV are unchanged. The template has no DV on D–I.

**Structure file (one `GclStructure` class, version-gated like GD/RLQ/CLQ):** v02 table roles `number`,
`submissionDate`, `feIncidentReference`, `caIncidentReference`, `grossCosts`, `recoveries`,
`submittingEntityCode`, `affectedEntityLei` (`GclTableColumns.Roles(version)`; v01 keeps `incidentReference`;
a role of the other version → "… is not part of GCL vNN"). `totals.grossCostsCell` / `totals.recoveriesCell`
(v02 only, required): A1 addresses, **configurable** (user: no hard-coded E7/F7); validated — single cell,
different columns (the totals row holds its cells by column), not the title / a field label or value / the
totals label, above `table.headerRow`. They may sit on another row than `totals.row`. Helpers
`TotalsGrossCell()` / `TotalsRecoveriesCell()` (v01: the amount column on `totals.row`), `DataColumns()`,
`TableRoles()`. The gate checks 9 cells (title + 8 headers).

**Shared code changes (v01 behaviour unchanged, its 66 unit + 19 integration tests untouched):** `GclReader`
reads `DataColumns()` and the totals cells; `IsUsed` = any of C–I (v02). `GclRequiredCell` / `GclNumberCell`
address the cell itself (`cell.Address`). `GclTotalSumCheck` has an overload (total column, amount column):
`Total at E7 (x) does not equal the sum of the incident rows F10:F1090 (y).`

**Catalogue: 37 ids** = v01's 33 minus `input-cell.incident-reference.{missing,duplicate}` (unknown to v02's
`severityOverrides`), plus:

| id | Default | Check | Cell |
|---|---|---|---|
| `input-cell.{fe-incident-reference,ca-incident-reference,submitting-entity-code,affected-entity-lei}.missing` | Error | MissingResponse | D/E/H/I{n} of a used row |
| `input-cell.fe-incident-reference.duplicate` (`GclDuplicateIncidentEntityCheck`) | Error | SanityCheck | D{n}: the PAIR (reference, LEI) repeats an earlier used row — trimmed, case-insensitive; one incident may take one row per affected entity; skipped when either is missing. `Incident reference 'X' for affected entity 'Y' at D11 is already listed in row 10.` |
| `input-cell.affected-entity-lei.invalid` (`GclLeiFormatCheck`) | **Warning** | SanityCheck | I{n}: ISO 17442 — 20 chars A–Z/0–9 (case ignored, trimmed), last two digits, MOD 97-10 = 1; the message names the first failed rule (length / characters / check digits) |

Report order: fields, totals (E7, F7; sums), number frozen, gap, date rule/missing/conformance, D missing,
E missing, pair duplicate, F, G (missing/number), H missing, I missing, I invalid. Not checked: the
submitting entity's code format, the competent authority's reference for duplicates, anything cross-year.

**Tests:** unit `GclV02StructureLoaderTests`, `GclV02ProductionStructureAssetTests`, `GclV02ReaderTests`,
`GclV02ChecksTests` (exact 37-id catalogue), `GrossCostsLossesValidationV02TaskTests` (`GclV02TestData`:
rows 10–13, totals E7/F7, synthetic LEIs `TESTLEI…0135/0232/0329`). Integration `GclV02/`
(`GclV02Fixture` from the production file; clean = three incidents, rows 10–11 one incident for two
entities, totals 160.75 / 25): perturbations incl. totals entered at F7/G7, totals moved in the structure
file, a v01 workbook (gate Fatal `D9, E9, F9, G9, H9, I9` + B5 halt), and the auditor's
`templates/ITRQ_RefYear2025H2-2026H1_CustomFormat_Template.xlsx` (gitignored) against itself → the five
placeholders. End-to-end: `workflows/gcl-v02-validation-trial.json` (`GclV02EndToEndWorkflowTests`).
