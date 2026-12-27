# Branch Technical Audit & Two-Stage Issue Planning in Project Chat (`AuditBranch`)

## Goal

Add a dedicated `AuditBranch` Chat Harness mode to Project-level right-side Chat (`Issues` tab) so maintainers can inspect the repository's default branch or a chosen branch for high-value technical issues—architecture boundary violations, document/code contradictions, structural code smells, and verification/contract gaps—and turn selected findings into independent native Issue proposals that require explicit per-card human approval before publication.

## Two-Stage Workflow

1. **Stage 1 — Isolated Read-Only Technical Audit & Plan Refinement**
   - The maintainer selects **Audit Branch** from the Project Chat Session Launcher, optionally picks a target branch from the compact branch selector (defaulting to the repository's default branch) or names one in chat, and optionally adds a technical focus.
   - Harness resolves the target branch's verified revision, fetches missing Git objects if needed, and opens a read-only `PlanningCheckout` without mutating or reading stale state from the user's working checkout.
   - The Chat Agent inspects the branch using its `.devagents/setup.json` Context Map and current Open Issues, then returns a structured `BranchAuditPlan` containing 3–6 high-leverage candidates (or fewer if the branch is clean) across four technical categories:
     - `Architecture`: layering violations, cyclic dependencies, misplaced responsibilities, or violations of `Architecture` / `Principles` guidance.
     - `Contradiction`: conflicts between documentation/ADRs/configuration and implementation, or inconsistent invariants across modules.
     - `CodeSmell`: structural maintainability hazards, state-machine gaps, concurrency/lifecycle risks, swallowed errors, or high-coupling core paths.
     - `VerificationGap`: missing test coverage on critical paths or verification scripts out of sync with code contracts.
   - Every candidate must cite concrete file/symbol `evidence` and undergo deduplication against Open Issues (`existingIssueNumber` marks duplicates and defaults `recommended` to `false`).
   - Chat renders the numbered plan in Markdown and attaches a multi-select `ChatQuestionCard` (`audit_plan_select`) so the maintainer can either check the items to draft or reply conversationally to drop, merge, narrow, or re-focus items across multiple turns.

2. **Stage 2 — Independent Proposal Materialization & Per-Card Approval**
   - Once the maintainer submits the multi-select card or confirms in chat, Harness runs one batch drafting call to expand each confirmed candidate into a full, evidence-backed native Issue payload (title, background & evidence, technical scope, expected outcome, verifiable acceptance criteria).
   - Each drafted item becomes an independent `Pending` `ChatProposal` / `ChatDecision` bound to the audited `TargetBranch` and `ContextDigest` (or reuses a verified existing Issue).
   - Nothing is ever published automatically: the maintainer reviews each `ChatDecision` card individually and clicks **Approve**, **Reject**, or **Revise**.

## Branch Resolution & Checkout Isolation

- Branch resolution priority for `AuditBranch`:
  1. Explicit `targetBranch` passed from the UI branch selector.
  2. Explicit branch name mentioned in the owner's message that matches `IWorkspaceService.ListBranchesAsync`.
  3. The latest `BranchAuditPlan.Branch` in the active conversation (for follow-up turns).
  4. The repository's default branch.
- `WithChatProjectAsync` passes the repository full name to `ReadBranchAsync` so missing target revisions are fetched automatically, and falls back to `ResolveLocalBranchRevisionAsync` when a local-only branch is not on the remote.
- `ChatService.AuditBranch` opens an isolated `PlanningCheckout` for the resolved revision and disposes it when the turn completes.

## Dry-Run Simulation Contract (`Chat:SimulateIssuePublication`)

- `ChatPublicationOptions` (`"Chat"` configuration section) provides `SimulateIssuePublication` (default `false`).
- When enabled (e.g., via `appsettings.Local.json` in a preview build), `SimulatedGitHubIssuePublisher` implements `IGitHubIssuePublisher`, validates `OwnerApprovalReceipt` and `PayloadDigest`, and returns a local simulated `NativeIssue` (`https://dry-run.devagents.local/simulated-issues/<number>`) with zero remote network/GitHub calls.
- `ChatService.Publication` detects the `dry-run.devagents.local` host and records a `Simulated Issue (Dry-Run)` action event without opening external links or refreshing remote issues.

## Verification Plan

- `ChatModeRegistryTests`: verify `ChatModeId.AuditBranch` availability on Project `Issues` tab for both GitHub and GitLab.
- `BranchAuditChatTests`: verify `BranchAuditParser` validation/deduplication, two-stage `ChatService` audit/refinement/materialization with `PlanningCheckout`, non-default `TargetBranch` `ContextDigest` approval, and `SimulatedGitHubIssuePublisher` dry-run behavior.
- `DesktopChatExperienceTests`: verify `AuditBranch` launcher opening, `ShowAuditBranchSelector` + `AvailableAuditBranches`, `targetBranch` forwarding, and `ChatDecisionItem.IsSimulatedIssue`.
- Run `dotnet format` checks and `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1`.
