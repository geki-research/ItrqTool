---
paths:
  - "src/ItrqTool.Domain/**"
  - "tests/ItrqTool.Domain.Tests/**"
---

# Domain types: where each type family lives, and how to change a signature.

Moved from CLAUDE.md; loads when Claude reads or edits a matching file. The hard constraints in CLAUDE.md (non-negotiable rules, input posture, VCP) apply here too.

### Other Domain types — source is authoritative

For every Domain type other than the core task contract (in `.claude/rules/tasks.md`), the source under `src/ItrqTool.Domain/` is the
authoritative definition of signatures. Do not maintain a second copy here; read
the file. Index of type family → location:

| Type family | Source file(s) |
|---|---|
| Workflow graph: `WorkflowDefinition` (+ `SourceFilePath`), `TaskNode`, `TaskOutputRef` | `WorkflowDefinition.cs`, `TaskNode.cs`, `TaskOutputRef.cs` |
| Names: `FileNameRule` (what a plain Windows file or folder name may look like), `OutputNamePlaceholders` (grammar, `DescribeInvalidFileName`, `DescribeClash`) | `FileNameRule.cs`, `OutputNamePlaceholders.cs` |
| Workflow loading: `IWorkflowLoader` (+ `Check(text, path)`), `WorkflowLoadResult`, `WorkflowLoadFailure` | `IWorkflowLoader.cs`, `WorkflowLoadResult.cs`, `WorkflowLoadFailure.cs` |
| Excel I/O (legacy; `ClosedXmlExcelReader` is a throwing stub — see "Excel reading" in `.claude/rules/tasks.md`): `IExcelReader`, `ExcelSheet`, `ExcelCellValue`, `IExcelWriter`, `ExcelWorkbookData`, `ExcelSheetData` | `IExcelReader.cs`, `ExcelSheet.cs`, `ExcelCellValue.cs`, `IExcelWriter.cs` |
| Excel structure metadata (the reader every task uses): `IExcelStructureReader`, `ExcelRowStructure`, `ExcelCellStructure` (text, DV type/formula/operator/formula2, `IgnoredDataValidation`, CF operator/type/value/value2, `NativeValue`, `IsCoveredByMerge`, `CoveringRange`); `ResolveDefinedNameValues` resolves a named-range List DV source to its backing-cell values | `IExcelStructureReader.cs` |
| Template writing (inject tasks): `IExcelTemplateWriter` (`Populate`, multi-sheet `PopulateSheets`, DV rules `ApplyValidationRules`), `CellWriteEntry`, `SheetWriteBatch`, `DvRuleSpec`, `DvWriteEntry`, `SheetRuleBatch` | `IExcelTemplateWriter.cs` |
| A cell with two DV rules, returned by both workbook writers and `GetOverlappingRules`: `OverlappingRule` | `OverlappingRule.cs` |
| Strict UTF-8 reading of JSON files: `JsonTextFile`, `NotUtf8Exception` | `JsonTextFile.cs` |
| JSON editor file port: `IEditableTextFileStore` (+ `EditableTextFile`, `FileStamp`, …) | `IEditableTextFileStore.cs` |
| Validation output: `ValidationReport`, `ValidationFinding`, `ValidationCheck`, `FindingEvaluation`; checklist: `IFeedbackChecklistWriter`, `FeedbackChecklistRow`, `FeedbackChecklistWriterOptions`, `ChecklistColumn` | `Validation/*.cs` |
| CLQ/RLQ reporting: `HtmlDiffReportData`, `HtmlDiffQuestion`, `HtmlDiffChangedQuestion`, `HtmlDiffUnchangedQuestion`, `IHtmlReportWriter`; shared with General Data: `HtmlDiffCell`, `HtmlDiffCellChange`, `HtmlDiffRename` | `Reporting/HtmlDiffReportData.cs`, `Reporting/HtmlDiffCells.cs`, `Reporting/IHtmlReportWriter.cs` |
| General Data reporting: `HtmlDiffGeneralDataReportData` + `HtmlDiffGeneralData*` members, `IHtmlGeneralDataDiffReportWriter` | `Reporting/HtmlDiffGeneralDataReportData.cs`, `Reporting/IHtmlGeneralDataDiffReportWriter.cs` |
| Cell-range reporting: `HtmlDiffCellRangeReportData`, `HtmlDiffCellRangeChangedCell`, `HtmlDiffCellRangeUnchangedCell`, `IHtmlCellRangeDiffReportWriter` | `Reporting/HtmlDiffCellRangeReportData.cs`, `Reporting/IHtmlCellRangeDiffReportWriter.cs` |
| Identity check reporting: `HtmlIdentityCheckReportData` + `HtmlIdentity*` members, `IHtmlIdentityCheckReportWriter` | `Reporting/HtmlIdentityCheckReportData.cs`, `Reporting/IHtmlIdentityCheckReportWriter.cs` |

Non-obvious semantics live where they apply: workflow identity/group derivation under "Workflow
definition format" (`.claude/rules/workflows.md`); DV/CF capture, display and comparison (no muting — the old List-CF mute is
gone) and sheet-order tabs in the diff skills.

### Changing a domain type signature
1. Update the source in `src/ItrqTool.Domain/` (authoritative for signatures).
2. Update the relevant call sites.
3. Architecture tests and unit tests will identify all call sites that need updating.
