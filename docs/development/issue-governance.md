# GitHub Issue Governance & Release Conventions

This document defines how `TedToolkit/DevAgents` organizes work using GitHub's native Issue, Project, Discussion, and Milestone features.

## Core principle: Orthogonal dimensions, minimal labels

Each GitHub feature owns **one distinct dimension** so metadata never duplicates or drifts:

| GitHub Feature | Single Responsibility | How `DevAgents` Uses It |
| --- | --- | --- |
| **Issue Types** | *What kind of work is this?* | `Feature` (new capability), `Task` (scoped engineering work), `Bug` (defect/regression). Replaces redundant `bug` / `enhancement` labels without adding a separate `Epic` type. |
| **Issue Fields** | *Priority, effort, and schedule* | Organization-level fields (`Priority`: Urgent / High / Medium / Low; `Effort`: High / Medium / Low; `Start date`; `Target date`). Priority and effort live here, never in Labels. |
| **Sub-issues** | *Work breakdown & progress* | Two-level hierarchy: parent tracking `Feature` or `Task` -> atomic leaf `Feature` / `Task` / `Bug`. Only leaf Issues are dispatched for implementation; parent tracking Issues aggregate progress. |
| **Dependencies (`blocked_by`)** | *Technical ordering* | Native `blocked_by` / `blocking` links define prerequisite order. Only leaf Issues with all blockers closed enter active execution. |
| **Milestones** | *Release target* | Strictly SemVer release targets (`0.1.0`, `0.1.1`, `0.2.0`; optional `v` prefix). Milestones define release commitment and drive release publication. Keep no `Backlog` or `Future` Milestones; keep at most 2–3 open Milestones at a time. |
| **Discussions** | *Open-ended ideation & Q&A* | Ideas, Architecture RFCs, and user Q&A live in GitHub Discussions. Promote agreed proposals to Issues via **Create issue from discussion**. |
| **Assignees** | *Active ownership lock* | Assigned = claimed / actively in progress (human or DevAgents worktree). Unassigned = available in the pool. |
| **Linked PRs & State Reasons** | *Delivery closure* | Use `Closes #N` in PR bodies for full completion, `Refs #N` for partial delivery. Close Issues with accurate State Reasons (`Completed`, `Not planned`, `Duplicate`). |
| **Pinned Issues & Projects (v2)** | *Navigation & execution board* | Pin up to 3 high-signal Issues (active parent tracking Issue, roadmap index). Use a GitHub Project (v2) board for views (Kanban, Ready/Unblocked Queue, Roadmap, Sub-issue hierarchy) and status automation. |
| **Labels** | *Minimal community flags* | Keep Labels minimal (e.g. `good first issue`, `help wanted`). Avoid duplicating Type, Priority, or Status in Labels. |

## Issue Acceptance & Milestone Scheduling

`DevAgents` separates **accepting** an Issue from **scheduling** it into a SemVer release:

1. **Untriaged (Triage)**: Newly opened Issues start without `Priority` or `Milestone`. Maintainers review them during triage—closing out-of-scope items as `Not planned` or moving open-ended ideas/Q&A to GitHub Discussions.
2. **Accepted / Backlog**: Issues that are valid and accepted for future work carry an `Issue Type` (`Feature` / `Task` / `Bug`) and `Priority` Field, with **Milestone left blank**. Accepted Backlog Issues stay open as the candidate pool and are **not** dispatched for implementation until scheduled.
3. **Scheduled / Committed**: An Issue enters active release scope only when a maintainer assigns a concrete SemVer **Milestone** (`0.1.0`, `0.1.1`, `0.2.0`). Only unblocked leaf Issues belonging to the active Milestone (or an explicit `milestone/<version>` integration branch) enter active execution.

### SemVer Milestone hygiene

- **Patch Milestones (`X.Y.Z`, `Z > 0`)**: Reserved for bug fixes, reliability hardening, and stabilization following `X.Y.0`. New features belong in the next minor Milestone (`X.(Y+1).0`).
- **Keep Milestones bounded**: Maintain at most 2–3 open Milestones (the active release, an optional stabilization patch, and the next minor).

## PR Milestone Policy & CI Guardrails

Milestone ownership differs between Release PRs and standard development PRs so progress counters never double-count and metadata never drifts:

| PR Target | PR Milestone Field | Linked Issue & CI Enforcement (`build/validate-pr-milestone.ps1`) |
| --- | --- | --- |
| **Release PR (`-> main`)** | **Required** (SemVer Milestone, e.g. `0.1.0`) | `format` job requires a valid open SemVer Milestone on the PR. **Draft** warns if open non-PR Issues remain in that Milestone; **Ready for review** blocks until all open Issues are closed or moved to a later Milestone. |
| **Standard PR (`-> development`, `milestone/<ver>`, `hotfix/<ver>`)** | **Leave unset** | Milestone lives on the linked Issue(s) only. CI requires `Closes #N` / `Refs #N` (exempting `chore:`, `ci:`, `docs:`, `build:`, `test:` PRs) and checks that every linked Issue's Milestone is open and matches the target branch's active Milestone (**Draft** warns on missing/future Milestones; **Ready for review** blocks). When a PR includes `Closes #N` alongside a secondary `Refs #M` (such as a multi-release parent tracking Issue), CI validates the closing Issue(s)' Milestone so parent tracking references do not block delivery. |

## End-to-end Issue lifecycle

```mermaid
flowchart LR
    A["Discussions or YAML Issue Form"] --> B["Triage<br/>Set Type, Priority Field, Milestone"]
    B -->|"Large initiative"| C["Parent Tracking Issue (Feature / Task)<br/>Break down Sub-issues & blocked_by"]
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
  - `config.yml`: Routes open-ended `Q&A` and `Ideas` to GitHub Discussions while keeping blank Issues enabled for parent tracking Issues.
- **Pull Request Template (`.github/PULL_REQUEST_TEMPLATE.md`)**: Enforces `Closes #N` / `Refs #N` linking, compatibility/migration notes, `./build/verify.ps1` & `dotnet format` evidence, and layering/localization checks.

## Dogfooding alignment with DevAgents

`DevAgents` synchronizes GitHub `IssueType` and `IssueFieldValues` (`NativeIssue.IssueType`, `NativeIssue.Fields`) and supports querying them in Desktop Issues. Repository governance and product capabilities evolve together—for example, tracking native Sub-issues, `blocked_by` dependencies, and `IssueType`/`IssueField` intake rules in [#143](https://github.com/TedToolkit/DevAgents/issues/143).

---

## Branching & Merge Policy

`DevAgents` uses a **dual-trunk (`development` + `main`) roll-forward model** aligned with Milestone-driven SemVer releases:

1. **`development` (default integration branch)**
   - Always tracks the **currently active Milestone** (for example `0.1.0`, then `0.1.1` or `0.2.0`).
   - PRs targeting the active Milestone merge into `development` via **Squash Merge** with `Closes #N`, keeping one clean commit per Issue/Task and automatically closing Issues and advancing Milestone progress upon merge.
2. **Holding future-Milestone work**
   - PRs targeting a later Milestone (for example `0.2.0` features while `0.1.1` is active) remain open/draft on their feature branches—or integrate on an optional temporary `milestone/<version>` branch (using DevAgents' `Target branch` Issue Field when applicable) if multiple PRs must be combined—and merge into `development` only once that Milestone becomes active.
3. **`main` (official release branch)**
   - Always matches the latest published official SemVer release (`vX.Y.Z`).
   - Never receives direct feature PRs. Promoted from `development` (or `hotfix/X.Y.Z`) via a Release Pull Request using **Merge Commit**, **never Squash Merge**, preserving per-PR history and `git bisect` utility.
4. **Short-lived task & hotfix branches**
   - `feat/*`, `fix/*`, `refactor/*`, and `docs/*` branch from `development` and are deleted after merge.
   - An optional `hotfix/X.Y.Z` branch from `main` is used only for urgent out-of-band fixes when `development` already holds unreleased next-minor work; otherwise releases strictly **roll forward** (once `0.2.0` ships, `0.1.x` receives no further patches).

## Milestone-Driven SemVer Releases & Bounded Nightlies

- **Version format**: Standard SemVer (`X.Y.Z`, e.g. `0.1.0`, `0.1.1`, `0.2.0`, `1.0.0`; official Git tags use `vX.Y.Z`).
- **Milestone as single source of truth**: Official release versions come from the Release PR's SemVer Milestone, not from `Directory.Build.props` `<Version>` (which stays as the local development baseline).
- **Official release flow**:
  1. Complete and merge target Issues for the active Milestone into `development` (or `hotfix/X.Y.Z`).
  2. After `development` CI passes, `.github/workflows/build.yml` automatically maintains a **Draft Release PR** (`development -> main`), seeding the lowest open SemVer Milestone and a starter changelog without ever overwriting human/AI edits to the PR description or Milestone.
  3. Before publishing, humans or AI curate the Release PR's description, confirm its Milestone, mark it **Ready for review** (running all required CI checks), and merge into `main` via **Merge Commit** (never Squash Merge).
  4. Merging into `main` automatically triggers **Release from Milestone** (`.github/workflows/release.yml`), which builds and verifies the release assets with that Milestone's SemVer version, creates immutable tag `vX.Y.Z`, publishes the **Release PR's description directly as the GitHub Release notes** (falling back to closed Milestone Issues only if the PR description is empty), and closes the Milestone only after publication succeeds.
- **Bounded Nightly pre-releases**: `.github/workflows/nightly.yml` runs daily at 20:00 UTC (04:00 UTC+8) when `development` has new unreleased commits, publishing SemVer prereleases (`<X.Y.Z>-nightly.<yyyyMMdd>.<seq>`, without a `v` prefix) and automatically pruning older Nightly releases and tags to keep only the latest 3.

## Repository Rulesets

Four active GitHub Repository Rulesets enforce the branching and merge policy consistently across human and AI contributors:

| Ruleset | Target Pattern | Core Rules |
| --- | --- | --- |
| **Protect `main`** | `refs/heads/main` | Block deletion and force push; require PR with **Merge Commit** only (disable Squash) and passing CI checks; no bypass needed because release automation runs after merge into `main`. |
| **Protect `development`** | `refs/heads/development` | Block deletion and force push; require PR (**Squash** only) + strict passing CI checks. |
| **Protect `milestone/*` & `hotfix/*`** | `refs/heads/milestone/*`, `refs/heads/hotfix/*` | Block force push; require PR (`squash` or `merge`) + passing CI checks; allow deletion after merge. |
| **Protect release tags** | `refs/tags/v*` | Block `update` and `deletion` so published tags remain immutable while `release.yml` can create new `vX.Y.Z` tags using `GITHUB_TOKEN`. |
