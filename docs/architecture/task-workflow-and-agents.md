# Task Workflow Execution, Agent Roles, and Precise Context Control

- Status: Maintainer-confirmed architecture for Issue #74 delivery, 2026-12-25.
- Governing principles: [Engineering principles](../principles/README.md) (`Deterministic software first`, `Govern AI through a harness`).
- Behavioral constraints: [ADR-002](../adr/ADR-002-agent-behavior-constraints.md).
- Related orchestration baseline: [Project and task orchestration](project-task-orchestration.md).

## 1. Governing AI Execution Principles

DevAgents governs every Task Workflow execution by four complementary rules:

1. **Deterministic software first (0 AI tokens)**: Software handles all predictable operations—pre-execution validation gates, Task classification defaults, isolated Git worktree creation and cleanup, checkpoint commits, squashing, verification script execution, `.trx`/JSON parsing, Markdown/link/secret/Frame checks, PR creation, and 30-second merge polling.
2. **Coalesce uncertain semantic judgment**: Related semantic decisions within the same boundary (such as Planning's profile + target files + slice design, or Documentation's fact-checking + authoring + self-polish, or Review's full finding batch) run in a single cohesive structured turn instead of fragmented micro-calls, while preserving mandatory isolation boundaries (TDD Red vs. Green and independent `Reviewer`).
3. **Precise, need-to-know AI context**: Supply every AI stage with *exactly* what its role and stage need—never bloated with unrelated slices, raw build logs, or unrequested file dumps, and never missing required inputs. Every stage prompt builder enforces a deterministic **Pre-Dispatch Completeness Guard** before an AI turn is dispatched.
4. **Mediate human intent via the front-desk `Chat` Agent**: Users should generally avoid prompting downstream execution Agents directly with raw or informal descriptions. Instead, the interactive `Chat` Agent translates user intent into unambiguous engineering and domain terminology (with clear scope, constraints, and verifiable acceptance criteria) before delegating to downstream Agents.

### Stage attempt identity

Before dispatching a stage, the coordinator persists a unique `AttemptId` on its running attempt. Runtime `RunId` and `SessionId` are optional provenance. The repository claim that accepts a result also checks the project, Task, current definition, latest workflow revision, stage and active attempt. Only the first accepted completion writes evidence and timing, emits a completion notification and permits downstream work. An identical replay has no effect. Conflicting or superseded results leave the accepted record intact and identify the rejected attempt in diagnostics.

Older attempts without an ID remain readable. Recovery may interrupt an orphan in the latest workflow revision, but an identity-free callback cannot settle it. Earlier workflow revisions remain immutable.

## 2. Mandatory Pre-Execution Validation Gate

Before dispatching `Planning` or any writable stage for a queued/started Task:

1. The coordinator checks whether `task.Current` (`DefinitionRevision`) already has a valid `Passed` `Validation` attempt (`TaskWorkflowStageKind.Validation`) or valid Prepare completeness proof.
2. **0-token fast path**: When valid proof exists, reuse it immediately without calling an AI model.
3. **Automatic validation**: When missing, invoke `ValidateTaskAsync` automatically. If validation reports missing or ambiguous requirements (`NeedsConfirmation`), pause the Task into `NeedsConfirmation` and surface the items rather than spending execution tokens on an incomplete specification.

## 3. Three Workflow Profiles & Zero-Extra-Token Classification

Tasks are classified along two orthogonal axes:
- **Mutates tracked repository files?** No → `Investigation` (Read-Only).
- **Affects executable program behavior / requires TDD proof?** No → `Documentation`; Yes → `CodeTdd`.

Mixed tasks (e.g., code feature + accompanying documentation) run under `CodeTdd` while allowing `Planning` to tag documentation-only `TaskImplementationSlice` items so they omit Red tests. Classification uses **0 extra AI calls**: `TaskWorkflowProfileClassifier.InferDefault` derives the initial profile deterministically from `TaskDefinition.Kind` and `Scope`, and the single `Planning` turn confirms the final profile and per-slice types.

### Feedback at the delivery gate

A pending approval ends the current dispatch. The owner can add notes and annotated images in the Task conversation without waking the Developer. A decision is scoped to the approval request and definition revision. A change request reopens the last implementation slice, then runs verification and independent review again.

Only the final implementation session is retained for owner feedback. Persist its runtime, session ID and optional profile directory on the workflow attempt. Resolve that attempt from the current workflow after worktree ownership validation. For code rework, prefer the previous Green implementation over the Red test session. An archived session starts fresh using the recorded owner guidance. Keep interactive Chat and read-only review separate. On delivery, archive the retained session through normal cleanup. The provider session is an optimization. The Task and feedback journals remain authoritative.

### Task worktree ownership

The coordinator keeps the branch assigned at delivery initialization, including any suffix needed to avoid another Task's branch. Under a lock in the Git common directory, the worktree manager checks the checkout root, common directory and linked registration. A writer must be on the assigned branch. An Investigation must be detached at its pinned commit. Local checkpoints can advance HEAD while the recorded base stays fixed until delivery records a rebase.

The linked Git administration directory stores the Task ID, branch, mode, initial base and a unique identifier. The worktree carries the matching identifier in its ignored `.devagents/worktree-id`. A legacy path can be adopted once when the Task delivery record supplies the matching path, branch and base and Git confirms the checkout. The adoption receipt survives removal of the linked registration. Missing or inconsistent evidence stops resume so the owner can inspect the checkout. Cleanup only authorizes local branch deletion after successfully removing its verified writer.

Delivery stages artifacts before cleanup. If a packaging command removes the local identifier, cleanup leaves the worktree and branch in place for inspection and the completed delivery is still recorded.

### Profile A: Documentation / Spec (`TaskWorkflowProfile.Documentation`)

| Stage | Actor | AI Turns | Work & Deterministic Boundaries | Pause / Resume Boundary |
| --- | --- | --- | --- | --- |
| **Pre-flight** | Harness | 0 | Validate prerequisites, capacity, and context fence. Allocate a directory under `.devagents/worktrees/` using the Task ID, a branch digest and a readable slug. | Reuse only a verified Task worktree and its recorded base. |
| **`Validation`** | Harness → AI if needed | 0–1 | Reuse current `Passed` proof (0 tokens) or run `Validation`; pause to `NeedsConfirmation` if incomplete. | Skips if already `Passed` |
| **`Planning`** | AI (`Planner`, read-only) | 1 | Output target doc inventory, outline, code/doc references to verify, and 1..N topic/file `Slices` (small single-doc tasks fold into 1 slice). | Persists `TaskWorkflowRevision` |
| **Slice `Implementation`** | AI (`Developer`, `WriteWorktreeCode`) + Harness | 1 / slice | Coalesced turn: verify referenced code facts → author/edit docs → self-polish. Harness enforces Frame (allowed doc paths only) and creates checkpoint commit. | Clean checkpoint commit per slice |
| **`Verification`** | Harness | 0 | Git diff Frame check, Markdown relative-link/local-path/fence/secret checks, plus configured setup verification script if applicable. | Re-runnable at 0 token cost |
| **`Review`** *(policy-governed)* | AI (`Reviewer`, independent read-only) | 0–1 | Optional for trivial doc fixes; enabled for ADR/architecture/principles docs. Outputs all findings in one turn. | Read-only; no worktree mutations |
| **`Delivery`** | Harness | 0 | Squash stage commits → push → Draft PR / Direct Commit → 30s merge polling → clean up worktree after confirmed merge. | Write-ahead intent prevents duplicate PRs |

### Profile B: Code / TDD (`TaskWorkflowProfile.CodeTdd`)

| Stage | Actor | AI Turns | Work & Deterministic Boundaries |
| --- | --- | --- | --- |
| **Pre-flight & Baseline** | Harness | 0 | Allocate/reuse worktree + branch; look up or record cached baseline verification for `TargetCommitSha`. |
| **`Validation`** | Harness → AI if needed | 0–1 | Reuse valid proof (0 tokens) or run `Validation`. |
| **`Planning`** | AI (`Planner`, read-only) | 1 | Architecture analysis + exact file boundaries + vertical `TaskImplementationSlice`s mapped to `CriterionIds`; omit standalone `AcceptanceTest` when 1 slice covers all criteria. |
| **`AcceptanceTest`** *(conditional)* | AI (`Developer`, `WriteWorktreeTests`) + Harness | 0–1 | Only for multi-slice tasks needing cross-slice acceptance proof; Harness verifies build succeeds and behavioral assertions fail (Red) → checkpoint commit. |
| **Slice `Test` (Red)** | AI (`Developer`, `WriteWorktreeTests`) + Harness | 1 / slice | Write failing slice tests → Harness runs Targeted verification and parses `.trx` to prove behavioral Red + Frame check (no prod edits) → Red checkpoint commit. |
| **Slice `Implementation` (Green)** | AI (`Developer`, `WriteWorktreeCode`, same slice session) + Harness | 1 / slice | Reuse the slice's `Test` session to write clean passing code → Harness runs Targeted + regression tests (`executed > 0, failed == 0`) + Frame check → Green checkpoint commit. |
| **Slice `Refactoring`** *(conditional)* | AI (`Developer`) + Harness | 0 (1 if triggered) | Triggered only by deterministic thresholds or `Review` request; Harness enforces `.new == .old` test outcomes. |
| **`Verification`** | Harness | 0 | Run full configured verification (`build/verify.ps1` + `dotnet format --verify-no-changes`), parse `verification.json`/`.trx`, emit `VerifiedCandidateEvidence`. |
| **`Review`** | AI (`Reviewer`, fresh read-only) | 1 | Inspect `TaskDefinition + git diff base..candidate + VerifiedCandidateEvidence + Context Map`; emit structured verdict and all findings in one turn. |
| **`Delivery`** | Harness | 0 | Squash → verify tree SHA matches verified candidate → push → Draft PR / Direct Commit → 30s merge polling → clean up worktree. |

### Profile C: Investigation / Read-Only (`TaskWorkflowProfile.Investigation`)

| Stage | Actor | AI Turns | Work & Deterministic Boundaries |
| --- | --- | --- | --- |
| **Pre-flight** | Harness | 0 | Allocate/reuse detached read-only worktree at `TargetRevision` (no candidate branch). |
| **`Validation`** | Harness → AI if needed | 0–1 | Confirm investigation scope, question, and deliverable format. |
| **`Planning` + `Implementation`** | AI (`Developer`, read-only) | 1 (or `1 + N` for multi-subsystem) | Small/medium investigations coalesce planning and evidence gathering into 1 turn; large audits split into read-only slices. Produces structured report with cited files/symbols/line ranges. |
| **`Verification`** | Harness | 0 | Verify `WorktreeTree.new == WorktreeTree.old`, cited local paths/symbols exist at `TargetRevision`, schema valid, secrets sanitized. |
| **`Review`** *(off by default)* | AI (`Reviewer`, read-only) | 0–1 | Enabled only for high-risk architectural audits. |
| **`Delivery`** | Harness | 0 | Persist report to Task result & Task Chat; route proposed follow-up Issues to Chat approval; clean up read-only worktree and mark `Done`. |

## 4. Review Feedback Loop & Re-Plan Semantics

```mermaid
flowchart TD
    R["Review (independent read-only)"] -->|"Approved"| D["Delivery (Harness)"]
    R -->|"ReworkTarget: Slice (localized)"| S["Batch blocking findings into affected Slice(s)"]
    S --> V["Verification (Harness)"] --> R
    R -->|"ReworkTarget: Replan (structural)"| P["New TaskWorkflowRevision r(n+1) → Planning"]
    P -->|"Prior findings + diff --stat + checkpoints"| E["Execute new/updated Slices"] --> V
    R -->|"ReworkTarget: Escalate or Budget Exhausted"| H["Pause → NeedsInput in Task Chat"]
```

- **`Approved`**: Proceed to `Delivery`.
- **`ReworkTarget.Slice`**: Localized issues inside existing slice(s) batch all blocking findings into one rework pass within the same `TaskWorkflowRevision`, followed by `Verification` and incremental `Review`.
- **`ReworkTarget.Replan`**: Structural/architectural gaps (missing slices, wrong module boundaries, cross-slice coupling, doc-structure rework) open a **new `TaskWorkflowRevision` (`Revision + 1`, same `DefinitionRevision`)**, keeping prior revisions (`r1`, `r2`, ...) in `TaskWorkflowView` and feeding prior Review blocking findings + `git diff --stat` + preserved checkpoints into the next `Planning` turn.
- **`ReworkTarget.Escalate` or Budget Exhausted**: Out-of-scope requirement changes, protected-path exceptions, or hitting hard loop budgets (`MaxSliceRetryAttempts`, `MaxReplanRounds`, `MaxReviewRounds`) pause the Task into `NeedsInput` in Task Chat.

## 5. Finalized 5-Slot Agent Role Configuration

Desktop exposes **5 focused Agent slots** (`Chat`, `Planner`, `Validation`, `Developer`, `Reviewer`) while `Verification` and `Delivery` remain 100% Harness (0 AI tokens):

| Desktop Slot | Underlying Roles Covered | Recommended Model Tier | Notes |
| --- | --- | --- | --- |
| **`Chat`** | Interactive Workspace / Project / Issue / Task Chat | Balanced or smart | Front-desk mediator: clarifies user intent into unambiguous domain/engineering terminology before delegating to downstream Agents; runs in an independent interactive concurrency pool. |
| **`Planner`** *(UI rename of `Prepare`)* | Issue Prepare + Task Workflow `Planning` (+ `IssueAuthor` fallback) | Smart / strong reasoning | Runs once per Prepare / Planning; backwards-compatible with persisted `AgentRole.Prepare` and optional `AgentRole.Planning`. |
| **`Validation`** | Task completeness validation & field fix suggestions | Fast / low-cost lightweight | Saves primary quota on short structured checks. |
| **`Developer`** | Execution across all 3 profiles (`Test`, `Implementation`, `Refactoring`, docs, investigation; `TestEngineer` fallback) | Strong coding (balanced cost) | Harness enforces per-stage least-privilege `AgentEffect` attenuation. |
| **`Reviewer`** | Independent read-only final `Review` | Smartest / highest reasoning | Final quality gate: Task iterates with `ChangesRequested` until Review approves; fresh isolated session without noisy development transcript. |

## 6. Precise AI Context Control & Per-Stage Contract Matrix

Every AI prompt is assembled in a fixed, cache-friendly prefix order:
1. `[Static Role Instructions & JSON Output Schema]`
2. `[Stable Layer-0 Repository Context Map + Role Routing Hint]` (from `ProjectContextMapBuilder`)
3. `[Immutable TaskDefinition]`
4. `[Dynamic Stage Payload: Current Slice / Compact Handoff / Extracted Failure Digest]`

| Stage | Required Inputs (Must Not Omit) | Explicitly Excluded (Must Not Inject) | On-Demand Tools (Layer 2) | Deterministic Completeness Guard |
| --- | --- | --- | --- | --- |
| **`Validation`** | `TaskDefinition`, target branch & revision, deterministic Layer-1 evaluation summary | Worktree diffs, other Tasks' logs, raw repo files | Read-only repo (optional) | Rejects if `TaskDefinition` is null or archived |
| **`Planning`** | `TaskDefinition`, Layer-0 Context Map (`Planner` hint), default inferred profile; if Re-Plan: prior Review blocking findings + `git diff --stat` | Raw Stage 3/4 transcripts, full file contents of unrelated modules, raw build logs | Read-only repo with symbol navigation when available | Rejects if `Title`/`Objective` or `ContextMap` is empty |
| **`Documentation Implementation`** | `TaskDefinition`, Layer-0 Context Map (`Developer` hint), current `Slice` (`Title`, `Objective`, `TargetFiles`), compact passed-slice handoff, optional `FailureDigest` and resumed status count | Other pending slices' prompts, raw conversation logs, unrelated code files | Read/write docs in worktree; read-only code to verify facts | Rejects if `Slice`, `TargetFiles`, or `ContextMap` is missing |
| **`Code Test (Red)`** | `TaskDefinition`, current `Slice` + bound `CriterionIds`, Layer-0 Context Map (`TestEngineer` hint), `TargetFiles`, compact passed-slice handoff | Unrelated slices, raw build logs from other tasks | `WriteWorktreeTests` + Targeted verify | Rejects if `CriterionIds` is empty |
| **`Code Implementation (Green)`** | Same slice `Test` session (or Red test paths + `FailureDigest` if fresh), `Scope` / `Constraints`, `TargetFiles` | Raw passing test logs, unrelated slices | `WriteWorktreeCode` + Targeted verify | Rejects if Red proof is missing |
| **`Refactoring`** | `Green` diff stat, analyzer/review targets, `Constraints` | Full conversation history | `WriteWorktreeCode` | Rejects if Green proof is missing |
| **`Investigation`** | `TaskDefinition`, Layer-0 Context Map, research question & output schema | Write tools, unrelated Tasks | Read-only repo | Rejects if `Objective` or `ContextMap` is empty |
| **`Review`** | `TaskDefinition`, `git diff base..candidate` (plus diff stat), `VerifiedCandidateEvidence`, Layer-0 Context Map (`Reviewer` hint) | Development trial-and-error chat logs, write tools | Read-only repo | Rejects if candidate SHA or `VerifiedCandidateEvidence` is missing |

## 7. Pause, Resume, Retry, Cancel, Restart Recovery & Engineering Optimizations

1. **Recovery in place on mid-stage pause**. `Pause` requests cancellation and waits for the active execution to settle. Cancellation alone cannot prove that all child writers exited. The original worktree and Git index remain the recovery source, including untracked files, binary contents, and partial staging. Pause never stages changes, exports a patch, resets, or cleans. The interrupted attempt records the location and any inspection problem. Confirm writers have stopped, inspect the tree, and resolve unmerged entries before resuming. If task storage fails, check storage and reconcile the interrupted attempt. `Resume` revalidates readiness and skips passed stages for the same definition. An interrupted slice gets a fresh Git status count without file contents. Until a checkpoint passes, retries and new definitions reusing the same directory must verify ownership and inspect the recorded worktree before writing and skip initial draft publication so staged work cannot be pushed prematurely. Legacy `task-*-wip.patch` files remain available for manual inspection and recovery. Pull request reviews use `.devagents/review-worktrees/` so that refresh and cleanup never target a legacy Task folder such as `.devagents/worktrees/review-42`.
2. **Target-Commit Baseline Verification Cache**: Cache baseline outcomes by `(ProjectStateId, TargetCommitSha, VerificationScriptDigest)` across Tasks sharing the same target commit.
3. **Deterministic Failure-Log Digest Extractor**: Compress `.trx`, `verification.json`, and compiler error output into a 20–50 line high-signal failure digest before feeding back to `Developer`.
4. **Bounded Read-Only Planning & 0-Token Validation Reuse**: Reuse valid `Validation` proofs at 0 tokens and fold small tasks into 1 slice.
5. **Throttled Live Progress & Auto-Reconnect**: Stream throttled progress into `TaskWorkflowView` and bottom-bar `Agent Activity`. Agent runs do not impose forced execution or stall timeouts; transient network disconnects automatically reconnect with capped exponential backoff (`2s` to `30s`) while preserving the active session/thread ID.
6. **Canonical Stage Titles & `ChangesRequested` Review Semantics**: `TaskWorkflowStageItem.DisplayTitle` and `Icon` align 1-to-1 with the Workflow Guide diagram (`SliceContext` shown separately), and `Review` rejections record `ChangesRequested` (never `Failed`) so Tasks continue iterating toward Review approval.

## 8. Unified AI Communication Hub & Frontend Decoupling Architecture

To ensure AI communication is governed in a single place and background AI operations never stall or disrupt the Desktop UI's responsiveness:

1. **Single AI Gateway (`AgentWorkflow` / `IAgentExecutionGateway`)**:
   - Every AI invocation across `Application` (`Chat`, `Issue` analysis, `Task` preparation/validation, and `TaskWorkflow` stages) funnels through `AgentWorkflow.ExecuteAsync(AgentExecutionRequest, ...)` — eliminating unbounded bypass paths.
   - Three isolated priority pools prevent contention: `Interactive` (capacity 1, Chat), `UserAction` (capacity 2, manual Validation/suggestions/analysis), and `Background` (capacity 2, Workflow stages and queued Preparation).
   - Non-interactive calls (`UserAction` and `Background`) enforce inactivity stall timeouts (`stallTimeout`) and unified `UsageLimited` recovery: recording account exhaustion and automatically retrying once on a healthy fallback profile when available.
2. **Non-Blocking `RuntimeService` Lock Splitting & Short-TTL Dispatch Cache**:
   - Fast in-memory state reads, snapshot updates, and preference persistence (`SetPreferenceAsync`, `AddProfileAsync`, `RemoveProfileAsync`, `RecordUsageLimitAsync`) use a lightweight in-memory `Lock` (`_stateLock`) that is never held across `await`.
   - CLI inspection and sign-in (`InspectAsync`, `SignInAsync`) acquire per-profile `SemaphoreSlim` gates (`_profileInspectGates`), so probing one runtime never blocks other profiles or frontend preference updates.
   - `PrepareRunAsync` uses a 30-second per-profile freshness TTL (`_dispatchFreshnessTtl`): fresh connected snapshots dispatch with zero CLI probes, and stale/unknown targets probe **only that single target profile** instead of triggering a full `RefreshAsync` across all profiles.
3. **Dual-Channel Workflow Events & UI Coalescing**:
   - `TaskWorkflowChangedEventArgs` carries `TaskWorkflowChangeKind`:
     - `StateChanged`: emitted only when persisted task/workflow state transitions occur; `WorkspaceBrowserViewModel` coalesces rapid bursts (~150ms) into a single disk reload / catalog refresh.
     - `LiveProgress`: emitted by a synchronous 300ms-throttled progress sink during AI streaming; `WorkspaceBrowserViewModel` updates only an in-memory `LiveWorkflowProgressText` binding in `TaskWorkflowView` and **never** triggers disk reads or full list reloads.
4. **Channel-Backed Workflow Scheduler & Orphan Recovery**:
   - `TaskWorkflowExecutionCoordinator` dispatches `StartOrResumeAsync` work items through a bounded-worker `Channel` queue rather than ad-hoc fire-and-forget loops.
   - On project read/open, `ReconcileOrphanedRunsAsync` deterministically transitions any stale `Running` attempts (not active in the current process) to `Interrupted` so the user can resume cleanly.
