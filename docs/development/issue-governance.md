# GitHub Issue Governance & Release Conventions

This document defines how `TedToolkit/DevAgents` organizes work using GitHub's native Issue, Project, Discussion, and Milestone features.

## Core principle: Orthogonal dimensions, minimal labels

Each GitHub feature owns **one distinct dimension** so metadata never duplicates or drifts:

| GitHub Feature | Single Responsibility | How `DevAgents` Uses It |
| --- | --- | --- |
| **Issue Types** | *What kind of work is this?* | `Epic` (parent tracking goal), `Feature` (new capability), `Task` (scoped engineering work), `Bug` (defect/regression). Replaces redundant `bug` / `enhancement` labels. |
| **Issue Fields** | *Priority, effort, and schedule* | Organization-level fields (`Priority`: Urgent / High / Medium / Low; `Effort`: High / Medium / Low; `Start date`; `Target date`). Priority and effort live here, never in Labels. |
| **Sub-issues** | *Work breakdown & progress* | Strict two-level hierarchy: `Epic` (parent) -> atomic leaf `Feature` / `Task` / `Bug`. Only leaf Issues are dispatched for implementation; parent Epics track aggregate progress. |
| **Dependencies (`blocked_by`)** | *Technical ordering* | Native `blocked_by` / `blocking` links define prerequisite order. Only leaf Issues with all blockers closed enter active execution. |
| **Milestones** | *Release target* | SemVer release targets (`vX.Y.Z`, e.g. `v0.1.0`, `v0.2.0`). Milestones define release scope and drive release publication. |
| **Discussions** | *Open-ended ideation & Q&A* | Ideas, Architecture RFCs, and user Q&A live in GitHub Discussions. Promote agreed proposals to Issues via **Create issue from discussion**. |
| **Assignees** | *Active ownership lock* | Assigned = claimed / actively in progress (human or DevAgents worktree). Unassigned = available in the pool. |
| **Linked PRs & State Reasons** | *Delivery closure* | Use `Closes #N` in PR bodies for full completion, `Refs #N` for partial delivery. Close Issues with accurate State Reasons (`Completed`, `Not planned`, `Duplicate`). |
| **Pinned Issues & Projects (v2)** | *Navigation & execution board* | Pin up to 3 high-signal Issues (active Epic, roadmap index). Use a GitHub Project (v2) board for views (Kanban, Ready/Unblocked Queue, Roadmap, Epic tree) and status automation. |
| **Labels** | *Minimal community flags* | Keep Labels minimal (e.g. `good first issue`, `help wanted`). Avoid duplicating Type, Priority, or Status in Labels. |

## End-to-end Issue lifecycle

```mermaid
flowchart LR
    A["Discussions or YAML Issue Form"] --> B["Triage<br/>Set Type, Priority Field, Milestone"]
    B -->|"Large initiative"| C["Epic Parent Issue<br/>Break down Sub-issues & blocked_by"]
    C --> D["Leaf Issue<br/>Scope, Acceptance Criteria, Verification"]
    B -->|"Scoped work / Bug"| D
    D -->|"Clear & unblocked"| E["Ready Queue<br/>Project Status = Ready"]
    E --> F["Claimed<br/>Assign + Isolated Worktree<br/>Status = In Progress"]
    F --> G["Draft / Ready PR<br/>Closes #N · Status = In Review"]
    G -->|"Merged"| H["Auto-closed (Completed)<br/>Unblocks downstream · Advances Milestone"]
```

## Templates & Entry Points

- **YAML Issue Forms (`.github/ISSUE_TEMPLATE/`)**:
  - `bug-report.yml` (`type: "Bug"`): Captures affected capability area, OS, version/SHA, provider/runtime context, reproduction steps, and Flight Recorder (`Ctrl+Shift+D` / `Cmd+Shift+D`) diagnostics.
  - `feature-request.yml` (`type: "Feature"`): Captures target area, goal, proposed UX, scope/non-goals, and optional acceptance criteria.
  - `engineering-task.yml` (`type: "Task"`): Captures affected architecture layers, scope/constraints, verifiable acceptance criteria, and `./build/verify.ps1` plan; reminds maintainers to set sidebar `Priority`/`Effort`, `Milestone`, `Parent Issue`, and `Blocked by`.
  - `config.yml`: Routes open-ended `Q&A` and `Ideas` to GitHub Discussions while keeping blank Issues enabled for `Epic` tracking.
- **Pull Request Template (`.github/PULL_REQUEST_TEMPLATE.md`)**: Enforces `Closes #N` / `Refs #N` linking, compatibility/migration notes, `./build/verify.ps1` & `dotnet format` evidence, and layering/localization checks.

## Dogfooding alignment with DevAgents

`DevAgents` synchronizes GitHub `IssueType` and `IssueFieldValues` (`NativeIssue.IssueType`, `NativeIssue.Fields`) and supports querying them in Desktop Issues. Repository governance and product capabilities evolve together—for example, tracking native Sub-issues, `blocked_by` dependencies, and `IssueType`/`IssueField` intake rules in [#143](https://github.com/TedToolkit/DevAgents/issues/143).

---

## Branching & Merge Policy

`DevAgents` uses a **dual-trunk (`development` + `main`) roll-forward model** aligned with Milestone-driven SemVer releases:

1. **`development` (default integration branch)**
   - Always tracks the **currently active Milestone** (for example `v0.1.0`, then `v0.1.1` or `v0.2.0`).
   - PRs targeting the active Milestone merge into `development` via **Squash Merge** with `Closes #N`, keeping one clean commit per Issue/Task and automatically closing Issues and advancing Milestone progress upon merge.
2. **Holding future-Milestone work**
   - PRs targeting a later Milestone (for example `v0.2.0` features while `v0.1.1` is active) remain open/draft on their feature branches—or integrate on an optional temporary `milestone/<version>` branch (using DevAgents' `Target branch` Issue Field when applicable) if multiple PRs must be combined—and merge into `development` only once that Milestone becomes active.
3. **`main` (official release branch)**
   - Always matches the latest published official SemVer release (`vX.Y.Z`).
   - Never receives direct feature PRs. Promoted from `development` via **Merge Commit** (or fast-forward), **never Squash Merge**, preserving per-PR history and `git bisect` utility.
4. **Short-lived task & hotfix branches**
   - `feat/*`, `fix/*`, `refactor/*`, and `docs/*` branch from `development` and are deleted after merge.
   - An optional `hotfix/vX.Y.Z` branch from `main` is used only for urgent out-of-band fixes when `development` already holds unreleased next-minor work; otherwise releases strictly **roll forward** (once `v0.2.0` ships, `v0.1.x` receives no further patches).

## Milestone-Driven SemVer Releases (No Nightly)

- **Version format**: Standard SemVer (`X.Y.Z`, e.g. `0.1.0`, `0.1.1`, `0.2.0`, `1.0.0`).
- **No Nightly & no shared release-PR automation**: Scheduled Nightly pre-releases and the shared `TedToolkit/TedToolkit` release-PR action are retired.
- **Release flow**:
  1. Complete and merge all required Issues for the active Milestone into `development`.
  2. Trigger the **Release from Milestone** workflow (`.github/workflows/release.yml`) from GitHub Actions or via `gh workflow run release.yml -R TedToolkit/DevAgents -f milestone=vX.Y.Z`.
  3. CI validates the Milestone and version, runs verification and packaging across the maintained CI targets (see [Development verification](verification.md#github-releases)), promotes `development` into `main` via **Merge Commit**, creates immutable tag `vX.Y.Z`, generates release notes from the Milestone's closed Issues, publishes the GitHub Release, and closes the Milestone only after publication succeeds.

## Recommended Repository Rulesets

Configure 4 GitHub Repository Rulesets to enforce the branching and merge policy consistently across human and AI contributors:

| Ruleset | Target Pattern | Core Rules |
| --- | --- | --- |
| **Protect `main`** | `refs/heads/main` | Block deletion and force push; require **Merge Commit** only (disable Squash); require passing CI checks; only maintainer / Release Workflow bypass. |
| **Protect `development`** | `refs/heads/development` | Block deletion and force push; require PR + passing CI checks; allow **Squash** (leaf PRs) and **Merge Commit** (branch promotion). |
| **Protect `milestone/*` & `hotfix/*`** | `refs/heads/milestone/*`, `refs/heads/hotfix/*` | Block force push; require PR + passing CI checks; allow maintainer deletion after merge. |
| **Protect release tags** | `refs/tags/v*` | Block force-update and deletion; restrict creation to maintainer / Release Workflow. |
