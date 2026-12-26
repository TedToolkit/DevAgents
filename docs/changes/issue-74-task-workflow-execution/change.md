# Implement Task Workflow stage execution with isolated worktrees and reliable pause, resume, and recovery

- Source: [DevAgents Issue #74](https://github.com/TedToolkit/DevAgents/issues/74)
- Architecture specification: [Task workflow and agent architecture](../../architecture/task-workflow-and-agents.md) (codifies the 3 Workflow Profiles, `Review → Re-Plan` rollover, 5-slot `Planner` role model, and **Precise, Need-to-Know AI Context Control**)
- Baseline: `development`

## Goal

Execute **Task Workflow** items (`TaskWorkflowRevision`, `TaskWorkflowStage`, `TaskImplementationSlice`, and `TaskWorkflowAttempt`) end-to-end so queued and started Tasks progress through their stages in isolated Git worktrees with:

1. A deterministic pre-execution **Validation gate**.
2. Dynamic **Workflow Profiles** (`Documentation / Spec`, `Code / TDD`, and `Investigation / Read-Only`) with zero-extra-token classification and mixed-task slice support.
3. Explicit **Review feedback loops** supporting both slice-level rework and full workflow **Re-Plan** (`TaskWorkflowRevision` rollover) within bounded loop budgets.
4. Deterministic **Harness Verification** and **Delivery** (zero AI tokens for routine scripts, Git operations, and PR polling).
5. Reliable cooperative **Pause**, **Resume**, **Retry**, **Cancel**, and **restart recovery**.

## Design Analysis — Part 1: Workflow & Process Design

### 1. Mandatory Pre-Execution Validation Gate
- Before dispatching `Planning` or any writable stage for a queued/started Task, the coordinator requires a current `Passed` `Validation` attempt (`TaskWorkflowStageKind.Validation`) for the active `DefinitionRevision`.
- **Zero-token fast path**: If `ValidateTaskAsync` already recorded a valid `Passed` attempt (or valid Prepare proof) for the current `DefinitionRevision` and target context, reuse it immediately with 0 AI tokens.
- **Automatic validation**: If no current `Passed` validation exists, run `ValidateTaskAsync` automatically before entering `Planning`. If validation returns `NeedsConfirmation` / `NeedsInput`, transition the Task to `NeedsConfirmation` (pausing queue dispatch and surfacing the missing items) rather than wasting execution tokens on an incomplete specification.

### 2. Three Concrete Workflow Profiles & Zero-Extra-Token Classification
Tasks are classified along two orthogonal axes:
1. **Mutates tracked repository files?** No → **Investigation / Read-Only**.
2. **Affects executable program behavior / requires TDD proof?** No → **Documentation / Spec**; Yes → **Code / TDD**.

Mixed tasks (e.g., implementing a feature and updating its design/reference docs) run under `Code / TDD` while allowing `Planning` to mark documentation-only `TaskImplementationSlice` items so they omit Red tests. Classification never spends an extra AI call: deterministic software infers the default profile from `TaskDefinition.Kind` and `Scope`, and the single `Planning` turn confirms the final profile and per-slice types.

#### Profile A: Documentation / Spec (`Documentation`)
| Stage | Actor | AI Turns | Work & Deterministic Boundaries | Pause / Resume Boundary |
| --- | --- | --- | --- | --- |
| **0. Pre-flight** | Harness | 0 | Validate prerequisites, capacity, and context fence; allocate or reuse `.devagents/worktrees/task-&{id}` and candidate branch. | Reuses existing worktree |
| **1. `Validation`** | Harness → AI if needed | 0–1 | Layer-1 deterministic checks; reuse current `Passed` proof (0 tokens) or run `Validation`, pausing to `NeedsConfirmation` if incomplete. | Skips if already `Passed` |
| **2. `Planning`** | AI (`Planner`, read-only) | 1 | Emit target doc inventory, outline, code/doc facts to verify, and 1..N topic/file `Slices` (small single-doc tasks fold into 1 slice). | Persists `TaskWorkflowRevision` |
| **3. Slice `Implementation`** | AI (`Developer`, `WriteWorktreeCode`) + Harness | 1 / slice | Coalesced turn: check referenced code facts → author/edit docs → self-polish (no `Test` Red or `Refactoring`). Harness verifies Frame and creates checkpoint commit. | Clean checkpoint commit per slice |
| **4. `Verification`** | Harness | 0 | Deterministic checks only: Git diff Frame check (allowed doc paths only, no protected files), Markdown relative-link/local-path/fence/secret checks, plus configured setup verification script if applicable. | Re-runnable at 0 token cost |
| **5. `Review`** *(policy-governed)* | AI (`Reviewer`, independent read-only) | 0–1 | Optional for trivial doc fixes; enabled for ADR/architecture/principle docs. Outputs all findings in one pass; may trigger slice rework or Re-Plan. | Read-only; no worktree side-effects |
| **6. `Delivery`** | Harness | 0 | Squash stage commits → push → create/update Draft PR or Direct Commit → 30s merge polling → clean up worktree after confirmed merge. | Write-ahead intent prevents duplicate PRs |

#### Profile B: Code / TDD (`CodeTdd`)
| Stage | Actor | AI Turns | Work & Deterministic Boundaries |
| --- | --- | --- | --- |
| **0. Pre-flight & Baseline** | Harness | 0 | Allocate/reuse worktree + branch; look up or record cached baseline verification for `TargetRevision`. |
| **1. `Validation`** | Harness → AI if needed | 0–1 | Reuse valid proof (0 tokens) or run `Validation`; pause to `NeedsConfirmation` on missing items. |
| **2. `Planning`** | AI (`Planner`, read-only + Passenger) | 1 | Single-turn architecture analysis + exact file boundaries + vertical `TaskImplementationSlice`s mapped to `CriterionIds`; omit standalone `AcceptanceTest` when 1 slice covers all criteria. |
| **3. `AcceptanceTest`** *(conditional)* | AI (`Developer`, `WriteWorktreeTests`) + Harness | 0–1 | Only for multi-slice tasks needing cross-slice acceptance proof; Harness verifies Targeted build succeeds and behavioral assertions fail (Red) → checkpoint commit. |
| **4a. Slice `Test` (Red)** | AI (`Developer`, `WriteWorktreeTests`) + Harness | 1 / slice | Write slice unit/integration tests → Harness runs Targeted verification and parses `.trx` to confirm true behavioral Red + Frame check (no production edits) → Red checkpoint commit. |
| **4b. Slice `Implementation` (Green)** | AI (`Developer`, `WriteWorktreeCode`, same slice session) + Harness | 1 / slice | Reuse the slice's `Test` session (high Prompt/KV cache hit) to implement clean passing code → Harness runs Targeted + regression tests (`executed > 0, failed == 0`) + Frame check (no weakened assertions) → Green checkpoint commit. |
| **4c. Slice `Refactoring`** *(conditional)* | AI (`Developer`) + Harness | 0 (1 if triggered) | Skipped by default; triggered only by deterministic thresholds (diff size, analyzer/style warnings) or `Review` request. Harness enforces `.new == .old` test outcomes. |
| **5. `Verification`** | Harness | 0 | Run full configured verification (`build/verify.ps1` + `dotnet format --verify-no-changes`), parse `verification.json` / `.trx`, and produce `VerifiedCandidateEvidence`. |
| **6. `Review`** | AI (`Reviewer`, fresh read-only) | 1 | Inspect `TaskDefinition + git diff base..candidate + VerifiedCandidateEvidence + Context Map` (no noisy dev transcript); emit structured verdict and all findings in one turn. |
| **7. `Delivery`** | Harness | 0 | Squash → verify candidate tree SHA matches verified tree → push → Draft PR / Direct Commit → 30s merge polling → clean up worktree. |

#### Profile C: Investigation / Read-Only (`Investigation`)
| Stage | Actor | AI Turns | Work & Deterministic Boundaries |
| --- | --- | --- | --- |
| **0. Pre-flight** | Harness | 0 | Allocate/reuse detached read-only worktree at `TargetRevision` (no candidate branch). |
| **1. `Validation`** | Harness → AI if needed | 0–1 | Verify investigation scope, question, and expected output format. |
| **2. `Planning` + `Implementation`** | AI (`Developer`, read-only + Passenger) | 1 (or `1 + N` for multi-subsystem) | Small/medium investigations coalesce planning and evidence gathering into 1 turn; large cross-subsystem audits split into read-only slices. Produces structured report with cited files/symbols/line ranges and optional follow-up Issue proposals. |
| **3. `Verification`** | Harness | 0 | Deterministic anti-hallucination checks: `WorktreeTree.new == WorktreeTree.old`, cited file paths/symbols exist in `TargetRevision`, schema valid, secrets sanitized. |
| **4. `Review`** *(off by default)* | AI (`Reviewer`, read-only) | 0–1 | Enabled only for high-risk architecture/audit investigations to check counter-examples and evidence sufficiency. |
| **5. `Delivery`** | Harness | 0 | Persist verified report to Task result & Task Chat; route proposed follow-up Issues to Chat approval (B05); clean up read-only worktree and mark `Done`. |

### 3. Review Feedback Loop & Re-Plan Semantics
A single `Review` pass does not assume only trivial local fixes; its structured verdict routes deterministically into one of four outcomes:

```mermaid
flowchart TD
    R["Review (independent read-only)"] -->|"Approved"| D["Delivery (Harness)"]
    R -->|"ReworkTarget: Slice (localized)"| S["Batch blocking findings into affected Slice(s)"]
    S --> V["Verification (Harness)"] --> R
    R -->|"ReworkTarget: Replan (structural)"| P["New TaskWorkflowRevision r(n+1) → Planning"]
    P -->|"Prior findings + diff --stat + checkpoints"| E["Execute new/updated Slices"] --> V
    R -->|"ReworkTarget: Escalate or Budget Exhausted"| H["Pause → NeedsInput in Task Chat"]
```

1. **Approved**: No blocking findings; proceed to `Delivery`.
2. **Slice-Level Rework (`ReworkTarget.Slice`)**: Issues are localized inside existing slice(s) (e.g., missing edge-case test, local bug, unclear doc paragraph). All blocking findings are batched into a single rework pass on the affected slice(s) within the current `TaskWorkflowRevision`, followed by `Verification` and incremental `Review`.
3. **Workflow Re-Plan (`ReworkTarget.Replan`)**: Review uncovers structural or architectural flaws—such as missing vertical slices, wrong module/file boundaries, cross-slice coupling, or a flawed documentation structure—that cannot be patched cleanly inside existing slices.
   - The coordinator opens a **new `TaskWorkflowRevision` (`Revision + 1`, same `DefinitionRevision`)**, retaining all prior revisions (`r1`, `r2`, ...) inspectably in `TaskWorkflowView`.
   - The next `Planning` turn receives the prior `Review` blocking findings, current `git diff --stat`, and preserved valid slice checkpoints so it adapts the plan on top of existing progress rather than re-exploring from scratch.
4. **Escalation (`ReworkTarget.Escalate` or Budget Exhausted)**: Out-of-scope requirement changes, protected-path exceptions, or exceeding deterministic hard limits (`MaxSliceRetryAttempts`, `MaxReplanRounds`, `MaxReviewRounds`) pause the Task into `NeedsInput` and surface actionable recovery choices in Task Chat.

### 4. Reliable Pause, Resume, Retry, Cancel & Restart Recovery
- **Pause (`TaskControlAction.Pause`)**: Cancels the Task's active `CancellationTokenSource` cooperatively, tears down child runtime processes within a bounded grace period, settles the active attempt as `Interrupted`, releases concurrency capacity, and halts further stages while preserving queue order, worktree, and already-`Passed` stages.
- **Resume (`TaskControlAction.Start` from `Paused`)**: Revalidates context fence, authority, and `TaskPrerequisiteState`; reuses the existing worktree and skips all `Passed` stages/slices in the current `TaskWorkflowRevision`—or opens a new `TaskWorkflowRevision` if `DefinitionRevision` advanced while paused.
- **Retry (`TaskControlAction.Start` from `Failed`)**: Appends a new `TaskWorkflowAttempt` on the failed stage within retry budgets without discarding prior `Passed` stages.
- **Cancel (`TaskControlAction.Cancel`)**: Aborts active execution, releases claims/capacity, marks `Cancelled` (archived), blocks downstream dependent Tasks, and safely cleans up the managed worktree while preserving persisted history.
- **Restart Reconciliation**: `ReconcileAfterRestartAsync` transitions stale `Running` attempts to `Interrupted` on startup and recovers existing worktrees/claims without duplicate worktrees or duplicate dispatch.

## Design Analysis — Part 2: Agent Roles, Context & Token Efficiency

### 1. Finalized 5-Slot Agent Role Configuration
Desktop exposes **5 focused Agent slots** aligned to genuine differences in model capability, latency, and isolation—while keeping `Verification` and `Delivery` 100% deterministic in Harness (0 AI tokens):

| Desktop Slot | Underlying Roles Covered | Recommended Model Tier | Rationale |
| --- | --- | --- | --- |
| **`Chat`** | Interactive Workspace / Project / Issue / Task Chat | Low-latency balanced | Latency-sensitive interactive UX; runs in independent interactive concurrency pool. |
| **`Planner`** *(renamed from `Prepare` in UI)* | Issue Prepare + Task Workflow `Planning` (+ `IssueAuthor` fallback) | Strongest reasoning | Runs once per Prepare / Planning; high leverage for getting boundaries, file targets, and slices right in one shot. Backwards-compatible with persisted `AgentRole.Prepare` and optional `AgentRole.Planning` overrides. |
| **`Validation`** | `TaskCompleteness` semantic validation & field fix suggestions | Lightweight / fast (e.g. Flash / Mini) | Short structured checks; saves primary quota. |
| **`Developer`** | Execution across all 3 profiles (`Test`, `Implementation`, `Refactoring`, docs authoring, read-only investigation; `TestEngineer` fallback) | Strongest Coding model | Main workhorse; Harness enforces per-stage least-privilege `AgentEffect` attenuation. |
| **`Reviewer`** | Independent read-only final `Review` | Strong reasoning or heterogeneous model | Prevents confirmation bias; runs once per candidate without noisy dev history. |

### 2. Coalescing Uncertainty & Four-Layer Context Strategy
1. **Cache-friendly stable prompt prefix**: Order every stage prompt identically (`[Static role & schema rules]` → `[Stable Layer-0 Context Map for TargetRevision]` → `[Immutable TaskDefinition]` → `[Dynamic Slice / compact handoff / failure digest]`) to maximize provider prompt/KV caching.
2. **Progressive disclosure + Passenger**: Reuse Issue #66 `ProjectContextMapBuilder` (Layer 0 Context Map + Layer 1 role routing + Layer 2 on-demand reads) and Passenger MCP (`outline`, `find_symbol`, `definition`, `diagnostics`) instead of dumping whole files.
3. **Deterministic compact handoff packets**: Pass bounded, deterministic summaries across stages (passed slice one-line outcomes, `git diff --stat`, and extracted failure digests) instead of raw conversation transcripts.
4. **Slice-scoped session reuse (`Per TDD slice` default)**: Reuse the runtime session/thread within a slice (`Test` → `Implementation` → `Refactoring`) where supported; start fresh across slices to prevent context rot and preserve clean Pause/Resume boundaries; always isolate `Reviewer`.

## Design Analysis — Part 3: Additional Engineering Optimizations

1. **Clean Checkpoint Recovery on Mid-Stage Pause (`wip.patch`)**: When Pause interrupts a writable stage mid-turn, export uncommitted worktree changes to a recoverable `wip.patch` under the Task's run artifact directory and reset the working tree to the last verified checkpoint commit. Resuming always starts from a clean, deterministic Git state while optionally offering the `wip.patch` diff summary to the resumed attempt.
2. **Target-Commit Baseline Verification Cache**: Cache deterministic baseline verification outcomes by `(ProjectStateId, TargetCommitSha, VerificationScriptDigest)` so multiple Tasks targeting the same commit reuse the baseline result at zero cost instead of repeating full solution builds.
3. **Deterministic Failure-Log Digest Extractor**: Deterministically parse `.trx`, `verification.json`, and compiler diagnostics into a compact 20–50 line high-signal failure digest before feeding failures back to `Developer`, avoiding thousands of raw log tokens.
4. **Bounded Read-Only Planning Exploration**: Enforce read-only `AgentEffect` confinement and concise structured output in `Planning`, reuse cached `Validation` proofs (0 tokens), and fold small single-file/single-topic tasks into 1 slice.
5. **Throttled Live Progress Streaming & Stall Protection**: Stream throttled `AgentRunEvent` progress summaries and elapsed timers to `TaskWorkflowView` and bottom-bar `Agent Activity`, paired with an inactivity/stall timeout alongside `AgentExecutionTimeoutMinutes` so hung runtimes cleanly settle as `Interrupted` and release capacity.

## Phased Implementation Plan

1. **Slice 1 — Execution Foundation + Documentation Workflow End-to-End**
   - Rename `Prepare` display label to `Planner` in Desktop UI/localization while keeping backwards compatibility for `AgentRole.Prepare` / `AgentRole.Planning`.
   - `TaskWorkflowExecutionCoordinator` (background scheduling, single active claim per Task, context fencing, capacity limits).
   - Mandatory `Validation`-before-execution gate with 0-token cached proof reuse.
   - Isolated Git worktree manager under `.devagents/worktrees/` + `wip.patch` pause recovery + target-commit baseline cache.
   - Writable `IAgentRuntime` + `DispatchPermit` / `AgentEffect` attenuation (ADR-002) + stall timeout protection.
   - `Planning` agent (`DevAgents.Agents`) producing `Documentation`, `CodeTdd`, and `Investigation` workflow profiles.
   - `Documentation` slice `Implementation` execution + deterministic Harness `Verification` (configured script + Markdown/frame/secret checks) + failure-digest extractor.
   - Cooperative `Pause` / `Resume` / `Retry` / `Cancel` / restart reconciliation + throttled live Desktop `TaskWorkflowView` & Activity updates.
2. **Slice 2 — Code TDD & Investigation Workflows**
   - `AcceptanceTest` + per-slice `Test` (Red proof validation rejecting build/infra errors) → `Implementation` (Green, slice session reuse) → conditional `Refactoring` with checkpoint commits and bounded rework loops.
   - `Investigation / Read-Only` workflow with anti-hallucination citation verification and Chat report/proposal delivery.
3. **Slice 3 — Independent Review Loop (`Review → Re-Plan`) & Deterministic Delivery**
   - Read-only `Reviewer` structured findings routing (`Approved` / `ReworkTarget.Slice` / `ReworkTarget.Replan` opening `TaskWorkflowRevision r(n+1)` / `Escalate`) with hard loop budgets.
   - Deterministic squash, Draft PR/MR or direct commit delivery, 30s merge polling, and safe worktree cleanup.

## Verification Plan

- TUnit tests using disposable Git repositories and controlled runtime fixtures covering:
  - Validation gate pass/reuse/`NeedsConfirmation` before execution.
  - Documentation workflow end-to-end (`Planning` → `Implementation` → Harness `Verification`).
  - Mid-stage (`wip.patch`) and between-stage `Pause` → `Resume` (including `DefinitionRevision` edit while paused).
  - `Retry` from `Failed`, `Cancel` with worktree cleanup, and `ReconcileAfterRestartAsync` recovery.
  - Target-commit baseline cache reuse, failure-log digest extraction, and `Review → Re-Plan` (`TaskWorkflowRevision` rollover + budget exhaustion).
- `dotnet format whitespace DevAgents.slnx --verify-no-changes` and `dotnet format style DevAgents.slnx --verify-no-changes`.
- `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1`.

## Architectural Hardening Addendum (AI Hub & Frontend Decoupling)

- Centralized all `Application` AI dispatch into `AgentWorkflow` (`IAgentExecutionGateway`) with three priority pools (`Interactive`, `UserAction`, `Background`), default stall timeouts for non-interactive runs, and automatic one-shot `UsageLimited` fallback.
- Split `RuntimeService` locking into fast in-memory `_stateLock` + per-profile `_profileInspectGates` and added a 30s per-profile dispatch-freshness TTL in `PrepareRunAsync` to eliminate full-runtime CLI probes and frontend settings/usage lock contention.
- Split `TaskWorkflowChangedEventArgs` into `StateChanged` (150ms UI-coalesced disk reloads) and `LiveProgress` (300ms throttled in-memory status updates with zero disk I/O), backed by a `Channel` workflow scheduler and startup/open orphan `Running` → `Interrupted` reconciliation.
