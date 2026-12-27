# Unified Task Delivery Management & Standardized Resolution Lifecycle

- Source: [DevAgents Issue #85](https://github.com/TedToolkit/DevAgents/issues/85)
- Pull Request: [DevAgents PR #86](https://github.com/TedToolkit/DevAgents/pull/86)
- Baseline: `development`

## Goal

Coordinate concurrent Tasks targeting the same repository and `TargetBranch` through a **Unified Branch Gatekeeper** (`TargetBranchDeliveryCoordinator`), and enforce a standardized end-to-end Task resolution and delivery lifecycle across all `TaskDeliveryMode` values (`DirectCommit`, `PullRequest`, `PullRequestSquashMerge`, `PullRequestMerge`) on both GitHub and GitLab.

## Key Design Decisions

1. **Strict Serial Branch Gatekeeper (Option A)**:
   - `TargetBranchDeliveryCoordinator` maintains a per-`(RepositoryIdentity, TargetBranch)` FIFO gate.
   - Tasks targeting different repositories or different branches deliver in parallel; Tasks targeting the same `(RepositoryIdentity, TargetBranch)` serialize their integration step (`FetchTargetBranchHeadAsync` → `FinalizeCandidateAsync` → drift rebase + deterministic re-verification → push → PR/MR ready transition → merge).
   - For `PullRequestSquashMerge` and `PullRequestMerge`, the Gatekeeper holds the branch gate while polling remote CI checks and executing the configured merge strategy.
   - For human-reviewed `PullRequest`, the Gatekeeper releases the branch gate immediately after pushing and transitioning the PR/MR from **Draft → Ready for Review**, while `ReconcileOpenPullRequestsAsync` observes external merge/close outcomes.

2. **Dual-Preservation Conflict Resolution + Mandatory Post-Conflict Review**:
   - On clean fast-path or clean rebase with passing deterministic verification, zero extra AI tokens are spent.
   - On Git text conflict or post-rebase verification failure, the Gatekeeper cleanly aborts the rebase, **releases the branch gate immediately** so other queued Tasks proceed, and bounces the Task back into a bounded integration rework loop.
   - `IntegrationConflictPromptBuilder` instructs `Developer` to preserve **both** upstream changes and the current Task's requirements (or return `Outcome = "FunctionalConflict"` if mutually exclusive).
   - Every resolved conflict is verified deterministically and audited by an independent `Reviewer` (`TaskReviewPromptBuilder.BuildConflictPreservation`); genuine functional conflicts escalate to `NeedsInput` (`DeliveryPhase = "FunctionalConflictEscalated"`) for human judgment.

3. **Standardized Task Lifecycle & Inheritable `DeleteRemoteBranchAfterMerge` Setting**:
   - **Intake**: Exclusive branch disambiguation (`EnsureExclusiveBranchName`), self-assignment on linked native source Issues (`AssignSourceIssuesToSelfAsync`), and Draft PR/MR creation with `AssignToSelf: true` across all PR-based `TaskDeliveryMode`s.
   - **Submission**: Finalized commits, `Closes #N` / `Refs #N` links in PR/MR descriptions, and Draft → Ready for Review transition.
   - **Cancel**: Closes only the Task's own unmerged PR/MR, unassigns self from source Issues not referenced by any other active Task, and cleans up the local worktree and branch.
   - **Remote Branch Cleanup**: Inheritable `WorkspaceScopeOverrides.DeleteRemoteBranchAfterMerge` (default `true`) exposed in Desktop Scope Settings across all 10 localization files.

4. **Dedicated `Delivering` Status & Delivery Tab Presentation**:
   - Added top-level `Delivering` status (`PreparedTaskStatus.Delivering` / `TaskDisplayStatus.Delivering`) between `Running` and `Done`, removing the redundant `Delivery` stage item from the Workflow tab and Workflow Guide diagrams.
   - `TaskDeliveryRecord.DeliveryPhase` and `StatusMessage` surface sub-phases (`QueuedForIntegration`, `Integrating`, `WaitingForChecks`, `ReadyForReview`, `Merged`, `DeliveredDirect`, `ConflictRework`, `FunctionalConflictEscalated`, `ClosedUnmerged`, `MergeBlocked`) in the Delivery tab alongside a manual Refresh action.

5. **CI/Token Efficiency, Non-Blocking Gate Yield & Workflow `NeedsInput` Chat UI**:
   - Initial Draft PR branch commits include `[skip ci]` so remote CI is not triggered on empty branches.
   - Adaptive CI polling backoff (`15s -> 30s -> 60s`) and a bounded CI gate wait (`_maxCiGateWait`) yield the branch gate back to queued Tasks when CI takes long, while `ReconcileOpenPullRequestsAsync` (invoked on startup, periodic project refresh, and manual Refresh) completes yielded `WaitingForChecks` and `ReadyForReview` PRs.
   - Re-added mandatory local verification on retry rebases (`RebaseAndVerifyOntoTargetAsync`) and skipped redundant worktree reset and dual-preservation Reviewer LLM calls when `RemoteChecksFailed` occurs without target branch drift (`IntegrationConflictPromptBuilder.BuildCiFailureFix`).
   - Added `ITaskService.RespondToNeedsInputAsync` and a chat-style `NeedsInput` composer + `TaskWorkflowActor.Human` owner reply bubbles directly inside `TaskWorkflowView`, allowing blocked Tasks to resume with human guidance without stalling the branch merge queue.
