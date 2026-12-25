# Issue #66: Simplify Project Setup with categorized `.gitignore`-style context rules and progressive disclosure

## Problem

1. `GitCheckoutInspector` currently hardcodes 6 fixed required paths (`docs/product/README.md`, `docs/principles/README.md`, `docs/architecture/README.md`, `docs/development/commits.md`, `docs/development/verification.md`, and `build/verify.ps1`), blocking workflows if any file is absent.
2. `ChatService`, `ManagedIssueService`, and `TaskPreparationService` eagerly inject full guidance file contents into every prompt, wasting tokens and failing to scale to directory patterns such as `docs/adr/**`.
3. The Desktop **Setup** tab displays `LastKnownDefaultBranch` as plain text and lists fixed Present/Missing statuses, while product/architecture/roadmap docs still describe a heavy Architect interview wizard.

## Design Summary

1. **Read-Only Default Branch Pill**: Display the repository's default branch in Desktop Setup using the same visual pill pattern as `TaskDetailView` (with `SourceBranch` icon and clickable remote link when available), alongside the observed target revision short SHA and a refresh action.
2. **Dedicated `.devagents/setup.json` (`schemaVersion: 1`)**: Store optional `verificationScript` and categorized `.gitignore`-style rule lines (`product`, `principles`, `architecture`, `testing`, `delivery`, `other`) in repository-local `.devagents/setup.json` with atomic writes and Native AOT-safe source-generated JSON serialization. Empty or missing configuration is non-blocking.
3. **Standard `.gitignore` Matcher**: Deterministically evaluate category rules against the target branch's Git tree (`git ls-tree -r --full-tree -z <revision>`), supporting comments, negation (`!`), root-anchored `/`, trailing `/`, `*`, `?`, `[...]`, and `**`, while rejecting unsafe paths (`..`, absolute/drive-prefixed paths) and surfacing diagnostics.
4. **Three-Layer Progressive Disclosure**:
   - **Layer 0**: Always inject a compact deterministic Repository Context Map (target branch/SHA, verification script status, matched paths, and extracted Markdown titles/frontmatter summaries, capped per category).
   - **Layer 1**: Inject concise role- and stage-aware routing hints.
   - **Layer 2**: Agents read full documents on demand via scoped read-only tools (with byte-budgeted fallback inlining when read tools are unavailable), while `ContextDigest` hashes rules + matched blob SHAs for exact staleness detection.
5. **Desktop Setup UI & Docs Alignment**: Redesign the Setup tab with `ProjectSetupView`, add auto-detection and live matched-file/Context Map previews, and update `docs/product/design.md`, `docs/principles/README.md`, `docs/architecture/project-task-orchestration.md`, and `docs/development-plan.md` (P15).

## Verification Plan

- Unit and integration tests for `GitIgnoreMatcher`, `RepositoryLocalProjectSetupStore`, `ProjectContextMapBuilder` / `ContextDigest`, and `ProjectSetupView` in `DevAgents.Tests`.
- Run `dotnet format DevAgents.slnx --verify-no-changes` and `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1`.
- Build Windows executable via `pwsh -NoProfile -NonInteractive -File ./build/publish.ps1 -RuntimeIdentifier win-x64 -Version 0.1.0.0 -OutputDirectory artifacts/release/issue-66`.
