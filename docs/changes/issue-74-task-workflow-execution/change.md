# Implement Task Workflow stage execution with isolated worktrees and reliable pause, resume, and recovery

- Source: [DevAgents Issue #74](https://github.com/TedToolkit/DevAgents/issues/74)
- Baseline: `development`

## Goal

Execute **Task Workflow** items (`TaskWorkflowRevision`, `TaskWorkflowStage`, `TaskImplementationSlice`, and `TaskWorkflowAttempt`) end-to-end so queued and started Tasks progress through their stages in isolated Git worktrees with:

1. A deterministic pre-execution **Validation gate**.
2. Dynamic **Workflow Profiles** (supporting Documentation/Spec, Code TDD, and Read-Only Investigation tasks without forcing unnecessary code-TDD stages onto non-code work).
3. Deterministic **Harness Verification** and **Delivery** (zero AI tokens for routine scripts, Git operations, and PR polling).
4. Reliable cooperative **Pause**, **Resume**, **Retry**, **Cancel**, and **restart recovery**.

## Design Analysis — Part 1: Workflow & Process Design

### 1. Mandatory Pre-Execution Validation Gate
- Before dispatching `Planning` or any writable stage for a queued/started Task, the coordinator requires a current `Passed` `Validation` attempt (`TaskWorkflowStageKind.Validation`) for the active `DefinitionRevision`.
- **Zero-token fast path**: If `ValidateTaskAsync` already recorded a valid `Passed` attempt (or valid Prepare proof) for the current `DefinitionRevision` and target context, reuse it immediately with 0 AI tokens.
- **Automatic validation**: If no current `Passed` validation exists, run `ValidateTaskAsync` automatically before entering `Planning`. If validation returns `NeedsConfirmation` / `NeedsInput`, transition the Task to `NeedsConfirmation` (pausing queue dispatch and surfacing the missing items) rather than wasting execution tokens on an incomplete specification.

### 2. Dynamic Workflow Profiles & Slice Planning
Forcing heavy code TDD (`AcceptanceTest` + Red `Test` + `Implementation` + `Refactoring`) onto every task kind wastes tokens and produces artificial test stages for documentation or research tasks. Instead, the `Planning` stage selects a concrete **Workflow Profile** from `TaskDefinition.Kind` and its acceptance criteria:

| Workflow Profile | Typical `TaskDefinition.Kind` | Stage & Slice Pipeline |
| --- | --- | --- |
| **Documentation / Spec** | `Documentation`, `Docs`, `Specification` | `Validation` → `Planning` (target doc inventory, outline, constraints, 1+ topic/file `Slices`) → per-slice `Implementation` (author/edit docs; omit `Test` Red and `Refactoring`) → `Verification` (**Harness / 0 AI**: configured verification script if present + deterministic Markdown link/path/diff-frame checks) → `Review` (policy-governed read-only review) → `Delivery` (**Harness / 0 AI**: squash + PR/commit) |
| **Code / TDD** | `Development`, `Feature`, `Bug`, `Maintenance`, `Refactor` | `Validation` → `Planning` (vertical `TaskImplementationSlice`s mapped to `CriterionIds`; omit standalone `AcceptanceTest` when a single slice covers all criteria) → per-slice `Test` (Red) → `Implementation` (Green) → conditional `Refactoring` (only when warranted) → `Verification` (**Harness / 0 AI**: `build/verify.ps1` / setup verification script + TRX parsing) → `Review` (independent `Reviewer` with bounded rework budget) → `Delivery` (**Harness / 0 AI**) |
| **Investigation / Read-Only** | `Investigation`, `Research`, `Audit` | `Validation` → coalesced `Planning` + read-only `Implementation` (evidence report or issue proposals) → `Delivery` (persist verified result; no target branch mutation) |

Starting implementation with **Planning + Documentation Workflow** validates the entire coordinator, worktree, Harness verification, Pause/Resume, and Desktop sync infrastructure on a clean, low-ambiguity loop before layering Code TDD Red/Green/Refactor gates on top.

### 3. Deterministic Verification & Delivery (0 AI Tokens)
- **Verification (`TaskWorkflowActor.Harness`)**: Deterministically executes the repository's configured verification script (`.devagents/setup.json`, e.g., `build/verify.ps1`) or deterministic fallback checks (such as Markdown relative-link/path integrity and Git diff-frame verification for documentation tasks) without invoking an AI model. AI is only engaged if verification fails and a bounded rework/fix turn is required.
- **Delivery (`TaskWorkflowActor.Harness`)**: Stage checkpoint commits, final squashing (preserving stage commit provenance), branch push, draft PR/MR creation or direct commit, and 30-second merge polling are deterministic Harness operations.

### 4. Reliable Pause, Resume, Retry, Cancel & Restart Recovery
- **Pause (`TaskControlAction.Pause`)**:
  - Cancels the Task's active `CancellationTokenSource` cooperatively and terminates child runtime processes cleanly within a bounded grace period.
  - Settles any in-flight `Running` attempt as `Interrupted` (or lets an in-progress atomic persistence commit finish cleanly at a safe boundary), releases background concurrency capacity, and halts subsequent stages.
  - Preserves queue order, the isolated `.devagents/worktrees/` checkout, checkpoint commits, and all already-`Passed` stage/slice evidence.
- **Resume (`TaskControlAction.Start` from `Paused`)**:
  - Revalidates context fence, registration/credential authority, and `TaskPrerequisiteState`.
  - Reuses the existing worktree and skips all `Passed` stages/slices in the current `TaskWorkflowRevision`, resuming from the `Interrupted` or next pending stage.
  - If the maintainer edited the `TaskDefinition` while paused (advancing `DefinitionRevision`), opens a new `TaskWorkflowRevision` aligned to the updated definition while keeping prior revisions intact.
- **Retry (`TaskControlAction.Start` from `Failed`)**:
  - Appends a new `TaskWorkflowAttempt` on the failed stage within the configured retry budget without discarding earlier `Passed` stages.
- **Cancel (`TaskControlAction.Cancel`)**:
  - Aborts in-flight execution, releases claims/capacity, transitions the Task to `Cancelled` (archived), blocks downstream dependent Tasks, and safely cleans up the managed worktree while retaining history and evidence.
- **Restart Reconciliation**:
  - `ReconcileAfterRestartAsync` transitions any stale `Running` attempts to `Interrupted` on startup and reconciles existing worktrees/claims without creating duplicate worktrees or duplicate dispatches.

## Design Analysis — Part 2: Agent Allocation, Context & Token Efficiency

### 1. Lean Role Mapping & Fallback Chain
Keep the 5 primary Desktop configuration slots (`Chat`, `Prepare`, `Validation`, `Developer`, `Reviewer`) and map workflow stages through a deterministic fallback chain rather than forcing users to configure 9 separate roles:
- `Planning` → `AgentRole.Planning` override if set, else `AgentRole.Prepare`, else `AgentRole.Developer`.
- `AcceptanceTest` / `Test` → `AgentRole.TestEngineer` override if set, else `AgentRole.Developer`.
- `Implementation` / `Refactoring` → `AgentRole.Developer`.
- `Review` → `AgentRole.Reviewer` (independent read-only session by default).
- `Verification` & `Delivery` → **Harness (deterministic software, 0 AI tokens)**.

### 2. Coalescing Uncertain Decisions (Fewer, Higher-Signal Turns)
Following the updated `Deterministic software first` principle:
- **Single-turn structured `Planning`**: Emits the Workflow Profile, exact target file/module paths, and `TaskImplementationSlice` definitions in one structured JSON response so downstream slices start directly at their target files instead of re-exploring the repository.
- **Single-slice folding**: Small tasks (e.g., 1–2 tightly coupled files or a focused doc update) fold into 1 slice and omit redundant `AcceptanceTest` / `Refactoring` stages.
- **Batched `Review` & rework**: `Reviewer` emits all structured findings in one pass; actionable blocking findings are batched into one rework pass rather than one AI round-trip per comment.

### 3. Four-Layer Token-Saving Context Strategy
1. **Cache-friendly stable prompt prefix**: Structure every stage prompt in fixed order—`[Static role & schema rules]` → `[Stable Layer-0 Context Map for TargetRevision]` → `[Immutable TaskDefinition]` → `[Dynamic Slice / compact handoff / failure summary]`—maximizing provider prompt/KV caching across attempts and slices.
2. **Progressive disclosure + Passenger**: Reuse Issue #66 `ProjectContextMapBuilder` (Layer 0 Context Map + Layer 1 role routing + Layer 2 on-demand reads) and Passenger MCP (`outline`, `find_symbol`, `definition`, `diagnostics`) so agents read only relevant symbols and documents rather than full files.
3. **Deterministic compact handoff packets**: Pass structured, bounded handoff summaries between stages (already-passed slice one-line summaries, `git diff --stat`, and exact verification failure lines) instead of replaying raw conversation transcripts.
4. **Session reuse by slice (`Per TDD slice` default)**: Reuse the runtime session/thread within a slice where supported (avoiding cold-start context re-ingestion), start a fresh session per slice to prevent context rot and keep clean Pause/Resume checkpoints, and enforce an independent read-only session for `Reviewer`.

## Phased Implementation Plan

1. **Slice 1 — Execution Foundation + Documentation Workflow End-to-End**
   - `TaskWorkflowExecutionCoordinator` (background scheduling, single active claim per Task, context fencing, capacity limits).
   - Mandatory `Validation`-before-execution gate.
   - Isolated Git worktree manager under `.devagents/worktrees/`.
   - Writable `IAgentRuntime` + `DispatchPermit` / `AgentEffect` attenuation (ADR-002).
   - `Planning` agent (`DevAgents.Agents`) producing `Documentation` and `CodeTdd` workflow profiles.
   - `Documentation` slice `Implementation` execution + deterministic Harness `Verification` (configured script + Markdown/frame checks).
   - Cooperative `Pause` / `Resume` / `Retry` / `Cancel` / restart reconciliation + live Desktop `TaskWorkflowView` & Activity updates.
2. **Slice 2 — Code TDD Workflow**
   - `AcceptanceTest` + per-slice `Test` (Red proof validation rejecting build/infra errors) → `Implementation` (Green) → conditional `Refactoring` with checkpoint commits and bounded rework loops.
3. **Slice 3 — Independent Review & Deterministic Delivery**
   - Read-only `Reviewer` structured findings + bounded rework routing.
   - Deterministic squash, draft PR/MR or direct commit delivery, merge polling, and safe worktree cleanup.

## Verification Plan

- TUnit tests using disposable Git repositories and controlled runtime fixtures covering:
  - Validation gate pass/fail/`NeedsConfirmation` before execution.
  - Documentation workflow end-to-end (`Planning` → `Implementation` → Harness `Verification`).
  - Mid-stage and between-stage `Pause` → `Resume` (including `DefinitionRevision` edit while paused).
  - `Retry` from `Failed`, `Cancel` with worktree cleanup, and `ReconcileAfterRestartAsync` recovery.
- `dotnet format whitespace DevAgents.slnx --verify-no-changes` and `dotnet format style DevAgents.slnx --verify-no-changes`.
- `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1`.
