# Prepare and manage Tasks from annotated Issues

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: in-progress -->
<!-- delivery-shape: single -->

<!-- approval-source: Maintainer confirmed local-only annotations, Task workflow stages and implementation slices, approved the reviewed contract with explicit continuation, and subsequently specified the simple Issues-style Task list, retained cancellation history, aligned query composer, side-by-side Issue content and annotations, full-width Issue title, passage annotations, list annotation indicators, persistent passage highlights, selection popup, automatically saved deletable annotation cards, a collapsed empty annotation pane, one Prepare agent run per Project and Issue target branch with a first structured Task definition version, and local commits without further push in the 2026-12-23 Issue #50 conversation. Subsequent maintainer feedback approved the Task Definition fields and requested direct human editing, a single action control per Task, status and branch filters, a compact dependency canvas and real status totals. The maintainer specified the Definition, Acceptance Criteria, Workflow and Delivery tab order, then requested one Details page including acceptance criteria, grouped direct inputs, prototype-style workflow cards, sequential sample references, and Project filtering in aggregate Tasks. The latest development changes are to be integrated while preserving their features. -->
<!-- candidate-binding: none -->

## Goal and rationale

<!-- section: goal-rationale -->

Enable a maintainer to turn selected repository Issues into independently deliverable Tasks and manage those Tasks through dedicated production desktop views. [Issue #50](https://github.com/TedToolkit/DevAgents/issues/50) follows the integrated Project, Issues and navigation changes (#47 and #52). The existing separate Issue analysis page requires the owner to inspect an intermediate engineering artifact, while Task detail is rendered as a text block beneath the Task list.

## Scope

<!-- section: scope -->

- Issue detail presents native content and editable, repository-local annotations for maintainer constraints, clarification and additional acceptance requirements. Prepare owns analysis and planning; it automatically captures validated Issue Definition revisions as internal planning and traceability evidence. Retire the standalone Analyze/Reanalyze action from Issue detail and Issue-scoped Chat.
- Project and aggregate Tasks lists share searchable Task rows and one contextual Start/Pause control with Cancel for each Task. Tasks have independent detail pages, navigable source Issues and dependencies, preparation evidence and scoped Chat. Preparation requests and clarification are available from the originating Issue and Chat.
- Preserve Task and Issue identities, source snapshots, existing definition revisions, coverage, receipts and queue history when opening older local stores. Keep native Issue state and publication under the existing provider authority.
- Expose evidence and actions from implemented application services. The separately planned dispatch, engineering-stage execution, review, delivery and merge-monitoring milestones supply future workflow evidence and controls.

## Behavior contract

<!-- section: behavior-contract -->
<!-- behavior-change: OB-01 -->

| ID | Observable boundary | Current | Expected | Preserved |
| --- | --- | --- | --- | --- |
| OB-01 | Issue preparation and Task inspection | Issue analysis is a dedicated Task tab; Tasks are selected in a list with concatenated detail text | Annotate Issues, Prepare the selection in one action, and inspect each admitted Task through a dedicated structured page | Validated requirement coverage, permanent references, current-source checks, receipts and scoped authority |

<!-- acceptance-case: AC-01 -->
### AC-01 — Annotate and Prepare Issues

```gherkin
Scenario: Prepare selected Issues with local guidance
  Given the maintainer has selected fresh open Issues and saved local annotations
  When they choose Prepare only or Prepare & queue
  Then preparation captures current native source, discussion and annotations and admits only validated Tasks with complete or explicitly unresolved requirement coverage

Scenario: Inspect native content alongside annotations
  Given the maintainer opens a managed Issue
  When the Issue detail page is displayed
  Then its full-width title appears above its original Markdown and editable annotations side by side, while its breadcrumb ends at the Issue reference

Scenario: Annotate a selected passage
  Given the maintainer selects text within the Issue document
  When they add and save an annotation
  Then the passage remains highlighted, its card and original text navigate in both directions, edits and deletion persist automatically, and saved annotations contribute to the Issues list count. The annotation pane collapses when there are no annotations.

Scenario: Prepare a selection grouped by its target branches
  Given selected open Issues in one Project declare two target branches
  When the maintainer prepares the selection
  Then each branch uses one read-only Prepare agent response for pending Issue Definitions and Task proposals against an isolated checkout of its verified revision
  And the admitted Task Definitions retain their branch, source coverage and verifiable acceptance proof
```

<!-- acceptance-case: AC-02 -->
### AC-02 — Find and inspect a Task

```gherkin
Scenario: Open a Task from its owning or aggregate list
  Given prepared Tasks and preparation requests exist across Projects
  When the maintainer searches, filters and opens a Task
  Then the dedicated Task page displays its stable reference, status, structured definition, linked sources, prerequisites, acceptance evidence and delivery information under its owning Project breadcrumb and Chat scope
```

<!-- acceptance-case: AC-03 -->
### AC-03 — Handle source changes and historical records

```gherkin
Scenario: Reopen existing work after a source or annotation change
  Given a persisted Task is bound to an earlier source and validated definition
  When the Issue or its local annotations change and the Project is reopened or prepared again
  Then historical Task revisions retain their original references and coverage, and changed inputs are detected before reuse or admission
```

<!-- acceptance-case: AC-04 -->
### AC-04 — Control individual Tasks

```gherkin
Scenario: Manage prepared Tasks from the list
  Given Tasks are available in the selected Project or aggregate scope
  When the maintainer uses an eligible Task row’s contextual Start/Pause action or Cancel menu
  Then that Task state reflects the authorized operation, cancelled Tasks leave the active list and their identity, definitions, source coverage and control history remain inspectable
```

<!-- acceptance-case: AC-05 -->
### AC-05 — Edit a Task Definition

```gherkin
Scenario: Revise a prepared or paused Task directly
  Given the maintainer opens the current definition of an unqueued or paused Task
  When they edit its title, objective, context, scope or constraint points, deliverable or existing acceptance outcomes and proofs
  Then saving revalidates its exact Project, target, sources, expected revision and editable field boundary
  And a new human-authored immutable revision preserves the Task identity, existing criterion identities, source coverage, prerequisites and historical evidence

Scenario: Reject a stale or ineligible edit
  Given the Task is queued, cancelled, its definition changed, or the editor's owning Workspace or Project changed
  When saving the editor
  Then the application rejects the edit without changing another Task or rewriting prior evidence
```

## Interaction and data contract

| Surface | Contents and interaction |
| --- | --- |
| Issue | A full-width title and provider link span the document and annotation panes. Original Markdown occupies the full body until a passage annotation is added by the floating selection action. The right pane shows editable and deletable current annotations; original passages remain highlighted and navigate to their corresponding cards. Changes save automatically. The breadcrumb ends at the Issue reference. The Issues list shows saved annotation counts, actionable preparation status links to scoped Chat and the shared Prepare action for single or multiple selected Issues. Chat can clarify requirements. Issue analysis history remains available as preparation and source evidence. |
| Tasks list | Follow the Issues layout with the same search composer pattern above a full-height list. Align the empty search prompt with the first filter action and give active filter chips their own right margin. Search by Task reference, title, source Issue and relevant content; status filter and stable sorting. Each row displays `&` reference, title, status, sources, target branch and dependency or blocker summary; aggregate rows include the owning Project. The title retains the normal Issue font size with bold weight. Source and dependency counts appear above the contextual Start/Pause action and Cancel menu. Status, branch and aggregate Project filters use the Issues search pattern. List/Canvas is aligned right; Canvas nodes display the title, reference, state and contextual action. The window status area shows live counts for the current scope. Open the title to navigate to the Task. |
| Preparation requests | Present in-progress, needs-input, failed and completed requests in their originating Issue context and scoped Chat, with clarification, rationale, created Tasks, verified checks and applicable retry. The Task Workflow includes the preparation history that produced the Task. |
| Task header | `&` reference, title, target branch, current status and blocker or active stage, the same contextual Task action and actual worktree branch when allocated. Breadcrumb: Project → Tasks → Task → active tab. |
| Details | Settings-style groups of direct editable title, objective, context, scope and constraint points, deliverable, and requirement-linked acceptance criteria and proof. Dependencies and related Issues remain navigable. The current Backlog or Paused definition is editable, and unsaved edits remain available during navigation. |
| Workflow | Prototype-style grouped stage and implementation-slice cards show recorded states and actual actor and attempt evidence in a selected-stage detail pane. Preparation, control and definition/workflow revision history remain available. |
| Delivery | Actual planning target, candidate and worktree information, delivery artifacts and integration evidence as supplied by the coordinator. |
| Chat | Existing scoped conversation and revision/clarification paths, using the exact Project, Task or preparation identity. |

One `&Task` owns one independently verifiable delivery and its revision history. An internal workflow stage or implementation slice belongs to that Task's execution history. The Planner splits multiple independently deliverable outcomes into separate Tasks, connected by explicit prerequisites where needed. The maintainer confirmed this hierarchy and local-only Issue annotations on 2026-12-23.

Task controls apply to existing stable identities. Start admits backlog Tasks to the queue or resumes a paused queue entry. Pause suspends a queued Task while retaining its queue order. Cancel terminates eligibility, removes it from the default active list, and preserves its identity, source coverage, definition history and durable control events. Existing cancelled coverage awaits explicit reconciliation before new overlapping preparation. The Cancelled filter and source Issue links expose historical Tasks. The maintainer confirmed cancellation with retained history and no physical deletion on 2026-12-23.

Human edits apply to the current definition of an unqueued or paused Task only. The save command binds the owning Workspace, Project, Task and expected revision, validates the current source and planning target, preserves existing requirement allocations, criterion identities and kinds, and retains prerequisites. A human revision receipt identifies the previous and new immutable definition digests and verified context. Earlier workflow evidence remains bound to its earlier revision. Sample preparation uses code-change Tasks and the same editing and lifecycle presentation, with repository-local state in `.devagents/tasks/preview.json` and sequential display references starting after existing managed Tasks. Preview identities use a disjoint range, and the reference resolver returns the underlying preview identity for navigation. Verified Project relink carries the preview file with its other local state. Unsaved local form drafts remain associated with the exact Task during navigation.

Annotations comprise an optional general Markdown note and independent passage comments attached to the managed Issue, with immutable saved revisions. A passage comment has a stable identity, the selected quotation, its observed source revision, an optional rendered text offset and its explanatory Markdown. Prepare freezes their content and revision together with the current native Issue and discussion evidence. The Issue Definition produced inside preparation provides stable requirement and criterion identities and the input to coverage validation; Task Definition is the execution contract the maintainer works with. Reusing a compatible definition is permitted when all its input evidence is current. Saving identical annotations is idempotent. Clearing or changing annotations creates a new revision and invalidates that compatibility, preserving the prior revision. When existing Tasks cover affected requirements, Prepare reports NeedsInput and the existing Task reports the applicable Blocked or unavailable queue state. The Task and its coverage remain available for historical inspection. The future source-coverage reconciliation capability owns resolution of material changes. Older stores with a general note or no annotation history retain their original annotation content and existing definition digests.

The preparation request records the input snapshot, attempted analysis/planning, questions, admission outcome and resulting Task IDs. Repeating Prepare for the same native source set and effective target within a Project reuses the durable request history, and each new attempt records its own captured annotation and available Issue Definition evidence, including failed or unresolved analysis before admission. Conflicts among native requirements, discussion and local annotations become NeedsInput and affected requirements await explicit clarification through the request or Chat. Independent complete requirements may proceed. Prepare groups selected Issues by Project and their explicit target branch or provider default. A group uses a temporary checkout of the verified commit and one structured agent run combining pending Issue definitions with Task proposals. The harness translates temporary keys to stable requirement identities and stores the accepted proposal plus source evidence. Preparation tracks many-to-many coverage and creates Backlog or queued Tasks according to the selected action.

## Constraints and risks

- Persisted compatibility is material because older Task revisions refer to Issue Definition digests. Extend provenance compatibly and preserve frozen evidence and local IDs.
- Capture and validate current source, discussion, annotation, target and project authority at admission. Concurrent edits and interrupted preparation must preserve recoverable state and prevent duplicate admission.
- Keep deterministic validation, orchestration and persistence in Application and Infrastructure. Desktop binds authoritative state and actions through Application.Contracts.
- Apply asynchronous results only to their owning Project and authority generation. Preserve search and scroll context through refresh, and present loading, empty, stale, disconnected and failure states distinctly.
- Follow the repository's shared desktop styles, localization, and C#/.NET/Avalonia requirements. Changes to dispatch authority, native publication, integration or Task ownership require further contract review.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

The Project and Issues changes (#47) and Workspace navigation changes (#52) are integrated on development (`663b28d818d278e55c2865c84ea776cc6ddca992`).

<!-- section: delivery-brief -->
## Delivery brief

Deliver the Task-centered preparation and inspection journey in one candidate. Establish the annotation and source-evidence contract first, then adapt preparation and historical reads, followed by the shared Task list, detail navigation and structured views. The likely owners are Application.Contracts, Application Issues and Tasks, repository-local JSON stores, and the Desktop workspace presentation. File layout and private implementation choices remain implementation decisions.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=component -->
<!-- primary-proof: AC-02 purpose=acceptance shape=component -->
<!-- primary-proof: AC-03 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-04 purpose=acceptance shape=component -->
<!-- primary-proof: AC-05 purpose=acceptance shape=integration -->

| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Controlled preparation captures annotation and native revisions, reports unresolved conflicts, rejects a stale concurrent edit at admission or queue and retains valid coverage | Repository Targeted verification of Task preparation and admission tests |
| AC-02 | Primary | Actual Avalonia controls search and filter Project and aggregate Tasks, open detail tabs, navigate related records and retry or clarify preparation with correct Chat context | Repository Targeted verification of Task desktop and Workspace navigation tests |
| AC-03 | Primary | Legacy and revised records reopen with stable IDs, unchanged historical digests, exact annotation snapshots including unresolved attempts, idempotent saves and revisioned clearing, and changed annotations block existing queued or deferred coverage | Repository Targeted verification of managed Issue and Task store tests |
| AC-04 | Primary | Individual Task row actions start, pause, resume and cancel while preserving their identities, queue history and source coverage | Repository Targeted verification of Task preparation and desktop control tests |
| AC-05 | Primary | Actual Definition editor persists an immutable owner revision, retains the source and criterion mapping, rejects a stale or ineligible edit, and checks the revision receipt when reopening | Repository Targeted verification of PreparationControlsTests, SamplePreparationTests and ApplyRevisionAsyncTests |
| All | Conditional | Release solution and affected existing contracts remain green | `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` |

<!-- section: completion-criteria -->
## Completion

Update the durable product and architecture documentation with the agreed behavior and data contract. Verify the exact candidate, review the migration and desktop interactions, and retain the applicable evidence. Use the prototype only as a visual reference while completing the real Task views. Remove the prototype after the Task experience is implemented and its production replacement is verified. Keep the pull request in draft during design and development.
