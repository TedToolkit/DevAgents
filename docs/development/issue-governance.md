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

## Dogfooding alignment with DevAgents

`DevAgents` synchronizes GitHub `IssueType` and `IssueFieldValues` (`NativeIssue.IssueType`, `NativeIssue.Fields`) and supports querying them in Desktop Issues. Repository governance and product capabilities evolve together—for example, tracking native Sub-issues, `blocked_by` dependencies, and `IssueType`/`IssueField` intake rules in [#143](https://github.com/TedToolkit/DevAgents/issues/143).

---

## Draft Proposal: SemVer Versioning, Milestone Releases, and Branching Strategy (Pending Confirmation)

> [!NOTE]
> This section records the proposed Milestone-driven SemVer release and branching model for maintainer review before modifying CI workflows or repository branch settings.

### Proposed branching model: Single-trunk `main` + on-demand `release/vX.Y`

1. **`main` (single default integration branch)**
   - All feature, bugfix, and docs PRs (`feat/*`, `fix/*`, `refactor/*`, `docs/*`) target `main` directly and use `Closes #N` to auto-close Issues and advance Milestone progress upon merge.
   - `main` must remain green (`run-build-project`, `format`, and cross-platform `verify` matrix).
   - Eliminates the redundant `development` -> `main` promotion PR (`maintain-release-pr`) and avoids delayed `Closes #N` Issue closure.
2. **Short-lived task branches**
   - Branch from `main`, stay scoped to one Issue, and delete after merge.
3. **On-demand `release/vX.Y` branches**
   - Created from a release tag only when a patch release (`vX.Y.Z`) is needed for an already shipped minor version while `main` has moved ahead.

### Proposed Milestone-driven SemVer releases

- **Version format**: Standard SemVer 2 (`X.Y.Z` for stable releases, `X.Y.Z-nightly.yyyyMMdd.N` for daily pre-releases from `main`), replacing CalVer (`yyyy.M.d.N`) and removing reliance on the shared `TedToolkit/TedToolkit` release-PR action.
- **Stable release flow**:
  1. Issues targeted for a release are assigned to its SemVer Milestone (e.g. `v0.1.0`).
  2. When the Milestone is ready, trigger the release workflow (e.g. `workflow_dispatch` selecting the Milestone or closing the Milestone).
  3. CI validates the Milestone/version, tags `main` (or `release/vX.Y`) with `vX.Y.Z`, builds and verifies all 4 platform packages, compiles release notes from the Milestone's closed Issues/PRs, and publishes the GitHub Release.
- **Nightly pre-release flow**:
  - Runs on `main` using the next active Milestone version (`X.Y.Z-nightly.yyyyMMdd.N`) so pre-release channels remain cleanly ordered above prior stable releases and below the upcoming `X.Y.Z` release.
