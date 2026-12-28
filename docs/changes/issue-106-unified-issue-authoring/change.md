# Unify Issue Authoring, Interactive Clarification Q&A, Project Setup `Issues` Category, and GitLab Native Issue Publication (#106)

## Goal

Unify Issue authoring across `DraftIssue`, `FollowUpIssue`, `ReviseProposal`, and `AuditBranch` Stage 2 onto a single `IssueWorkflow` + `ChatService.IssueAuthoring` pipeline, add interactive clarification Q&A before drafting when requirements are ambiguous, introduce a dedicated Project Setup `Issues` category with platform-aware GitHub/GitLab template detection, and enable native Issue publication for both GitHub and GitLab.

## Key Changes

1. **Project Setup `Issues` Category & Platform-Aware Templates**
   - Added `ProjectContextCategory.Issues = 6` to `ProjectSetupConfiguration` and `.devagents/setup.json` (schema v2 backward-compatible).
   - Updated `ProjectContextMapBuilder.DetectDefaults` to take `RepositoryPlatform?` and route:
     - GitHub Issue templates (`.github/ISSUE_TEMPLATE/**`, `.github/ISSUE_TEMPLATE.md`, `ISSUE_TEMPLATE.md`) and GitLab Issue templates (`.gitlab/issue_templates/**`) plus custom `docs/issues/**` and `docs/development/issues.md` into `Issues`.
     - PR/MR templates (`.github/PULL_REQUEST_TEMPLATE*` / `.gitlab/merge_request_templates/**`) into `Delivery`.
   - Extended `ProjectContextMapBuilder.ExtractSummary` and `GitCheckoutInspector.Setup` to extract `name` and `description` summaries from `.yml`/`.yaml` Issue Forms.
   - Added `ProjectContextRole.IssueAuthor` so Issue authoring prioritizes `Issues` templates and authoring guidelines.
   - Added `Issues` to `ProjectSetupViewModel` and all 10 localization files.

2. **Platform-Agnostic Native Issue Publication (GitHub + GitLab)**
   - Replaced `IGitHubIssuePublisher` with `IIssuePublisher`, `IPlatformIssuePublisher`, and `NativeIssuePublisherRouter`.
   - Implemented `IPlatformIssuePublisher` in `GitHubProjectProvider` and `GitLabProjectProvider`.
   - Enabled `DraftIssue`, `FollowUpIssue`, and `AuditBranch` proposal materialization for both GitHub and GitLab projects.

3. **Unified Issue Authoring, Quality Hardening, & Interactive Clarification Q&A**
   - Added `IssueAuthoringSchemas`, `IssueAuthoringPromptBuilder`, `IssueAuthoringParser`, and `IssueAuthoringJsonContext`.
   - Upgraded `IssueWorkflow` with `ClarifyOrAuthorAsync` and `DraftBatchAsync`, both wired to `AgentRole.IssueAuthor` (falling back to `AgentRole.Chat`) and `ProjectContextRole.IssueAuthor`.
   - Added `ChatService.IssueAuthoring.cs` with shared `MaterializeIssueProposalsAsync` used by both `PrepareIssueAsync` (`DraftIssue` / `FollowUpIssue` / `ReviseProposal`) and `AuditBranch` Stage 2.
   - Inlined `Issues` templates and `IssuesPrompt` directly into authoring prompts, aligned output structure with downstream `IssueDefinition` (`Objective`, `Background & Verified Evidence`, `Scope`, `Non-Goals / Out of Scope`, `Constraints`, `Acceptance Criteria & Verification`), and enforced click-first `ChatQuestion` clarification when material ambiguity remains.
   - Added read-only `PlanningCheckout` isolation and target branch selector support to `DraftIssue`, verified AI auto-proposed repository `Labels` and open `Milestone` (bound in `PayloadDigest`, forwarded to GitHub/GitLab, and displayed as badges), `FollowUpIssue` provenance/related-Issue linking, one-click in-app Issue navigation after publication, and click-first design-choice `clarifyingQuestions` in `AuditBranch` Stage 1.
