---
paths:
  - "tests/**"
---

# Test requirements per test project (the test-count baseline stays in CLAUDE.md).

Moved from CLAUDE.md; loads when Claude reads or edits a matching file. The hard constraints in CLAUDE.md (non-negotiable rules, input posture, VCP) apply here too.

## Testing requirements

### Architecture tests (`ItrqTool.Architecture.Tests`)
Must cover all five dependency rules listed in the Non-negotiable rules section.
Use `NetArchTest.Rules` with `FluentAssertions`.

### Domain tests (`ItrqTool.Domain.Tests`)
- `WorkflowGraph`: topological sort correctness, file order kept among ready tasks, cycle detection (must throw),
  missing input reference detection (must throw), single-node graph,
  disconnected multi-root graph.
- `ExcelCellValue.As<T>()`: type resolution for all supported CLR types.

### Application tests (`ItrqTool.Application.Tests`)
- `WorkflowSession`: all status transitions, input path resolution from upstream outputs,
  output path placement in working directory, hard stop on `Succeeded = false`,
  cancellation propagation, `Completed` state after last task succeeds,
  wipe-on-first-execution (pre-populated stale files deleted before first task's output written).

### Infrastructure tests (`ItrqTool.Infrastructure.Tests`)
- `JsonWorkflowLoader`: empty dir, empty/valid task lists, malformed JSON, missing required field,
  cycle, missing reference, identity/segment/path-length rejections, mixed valid+invalid files,
  non-JSON ignored, missing directory (throws `DirectoryNotFoundException`).

### Task tests (`ItrqTool.Tasks.Tests`)
Each task implementation must have:
- A success path test with a representative input file (use temp files).
- A failure path test (malformed input, missing expected column, etc.).
- A cancellation test verifying `OperationCanceledException` propagates.

Per-sheet diff-task test specifics are documented in the relevant sheet skill
(`.claude/skills/{clq-diff,rlq-diff,gd-diff}/`).

### Integration tests (`ItrqTool.Integration.Tests`)
The workflow-level tests build the real object graph via `CompositionRoot.AddItrqToolServices`.
- Smoke: a temp workflow runs to `Completed`; every declared output exists, every result `Succeeded`.
- DI smoke: every Scrutor-discovered `IWorkflowTask` resolves via `ITaskRegistry.FindTask`.
- Second session: a fresh session for the same workflow wipes a planted stale file on its first task.
- Per-stack trials (`ClqV01/`, `RlqV02/`, `RlqEDInject/`, …): exact-set perturbation + end-to-end runs
  of the committed trial workflows (see the stack's skill).
