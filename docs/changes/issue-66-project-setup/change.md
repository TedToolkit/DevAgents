# Issue #66: Simplify Project Setup with categorized `.gitignore`-style context rules, per-branch inheritance, and progressive disclosure

## Problem

1. `GitCheckoutInspector` previously hardcoded 6 fixed required paths (`docs/product/README.md`, `docs/principles/README.md`, `docs/architecture/README.md`, `docs/development/commits.md`, `docs/development/verification.md`, and `build/verify.ps1`), blocking workflows if any file was absent.
2. `ChatService`, `ManagedIssueService`, and `TaskPreparationService` eagerly injected full guidance file contents into every prompt, wasting tokens and failing to scale to directory patterns such as `docs/adr/**`.
3. The Desktop **Setup** tab displayed `LastKnownDefaultBranch` as plain text with fixed Present/Missing statuses, while product/architecture/roadmap docs still described a heavy Architect interview wizard.

## Design Summary

1. **Per-Branch Setup with Default-Branch Inheritance**:
   - The repository's Default Branch defines the base Setup configuration (with clickable remote branch link, short target revision, refresh action, and non-blocking diagnostics when the target revision is unavailable).
   - Non-default branches inherit every section (Verification and all 6 context categories) from the Default Branch by default and can break or restore inheritance per section (`LinkVariant` / `LinkVariantOff`) to apply branch-specific overrides.
2. **Dedicated `.devagents/setup.json` (`schemaVersion: 2`, backwards-compatible with `v1`)**:
   - Stores optional `verificationScript`, `verificationPrompt`, 6 categorized `.gitignore`-style path rules + optional Markdown prompts (`product`, `principles`, `architecture`, `testing`, `delivery`, `other`), and sparse per-branch `branches` overrides in repository-local `.devagents/setup.json` with atomic writes and Native AOT-safe source-generated JSON serialization.
   - Single-line auto-growing inputs auto-save immediately on debounce / blur, with compact matched-file flyouts and a clickable `?` Markdown syntax help flyout.
3. **Standard `.gitignore` Matcher**:
   - Deterministically evaluates category rules against the target branch's Git tree (`git ls-tree -r --full-tree -z <revision>`), supporting comments, negation (`!`), root-anchored `/`, trailing `/`, `*`, `?`, `[...]`, and `**`, while rejecting unsafe paths (`..`, absolute/drive-prefixed paths) and surfacing diagnostics.
4. **Three-Layer Progressive Disclosure & Markdown Display**:
   - **Layer 0**: Always inject a compact deterministic Repository Context Map (branch/SHA, verification script status + prompt, and per-category Markdown prompt blockquotes + matched paths with extracted Markdown headings or frontmatter summaries, capped per category), rendered inline in Setup with `MarkdownDocumentView`.
   - **Layer 1**: Inject concise role- and stage-aware routing hints.
   - **Layer 2**: Agents read full documents on demand via scoped read-only tools (with a byte-budgeted fallback when read tools are unavailable), while `ContextDigest` hashes branch rules, prompts, and matched blob SHAs for exact staleness detection.
5. **Docs & Principles Alignment**:
   - Updated `docs/product/design.md`, `docs/principles/README.md` (including rendering Markdown content with `MarkdownDocumentView`), `docs/architecture/project-task-orchestration.md`, and `docs/development-plan.md` (P15).

## Verification Plan

- Unit, store, progressive-disclosure, and Desktop headless tests in `DevAgents.Tests`.
- `dotnet format whitespace DevAgents.slnx --verify-no-changes` and `dotnet format style DevAgents.slnx --verify-no-changes`.
- `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` and GitHub Actions CI across Linux, Windows, and macOS.