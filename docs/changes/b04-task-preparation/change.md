# Prepare and persist structured Tasks from selected Issues

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: in-progress -->
<!-- delivery-shape: single -->

- Priority: P0
- Source: [Issue #14](https://github.com/TedToolkit/DevAgents/issues/14), B04 in the [self-development roadmap](../../development-plan.md) and [tracking Issue #2](https://github.com/TedToolkit/DevAgents/issues/2).
- Baseline: `development` at `6994221d1bf65b479def747a7ba66bfa630a8d79`.
- Governing records: [product design](../../product/design.md), [engineering principles](../../principles/README.md), [orchestration architecture](../../architecture/project-task-orchestration.md) and [ADR-001](../../adr/ADR-001-application-contracts-and-composition.md) and [ADR-002](../../adr/ADR-002-agent-behavior-constraints.md).
<!-- approval-source: maintainer 2026-12-21: approved independently reviewed B04 design SHA256 7BD217A43D5C42716B8A7BA00CBC362AD502B74C39FC6586E2C61B639F4F7E35 and explicitly authorized Issue publication, TDD implementation, and Draft PR; subsequently approved extending the unpublished version 1 Task contract with explicit Frame criteria and a durable verified preparation receipt after reviewing ADR-002/Rattle; then explicitly approved the normalized Task v2 contract and simplification before merge, including breaking compatibility with unreleased v1 test files -->
<!-- candidate-binding: none -->

<!-- section: goal-rationale -->
## Goal and rationale

A maintainer can select one or more current native Issues in a registered Project and obtain independently deliverable, durable, validated Task Definitions through the existing subscription runtime. Tasks and their source coverage can be inspected, deferred or queued in the production Desktop. The existing native Issue intake, read-only runtime and prototype already establish the inputs and intended interaction. Durable Task preparation is the next prerequisite for human decisions (B05) and isolated execution (B06).

<!-- section: scope -->
## Scope and non-goals

- Prepare manually selected Issues in one registered GitHub Project; support one-to-one, one-to-many, many-to-one and mixed associations. Structure the Planner response, validate it in the Application harness and atomically admit Tasks or record unresolved preparation. Reuse and preserve existing Task coverage and identity.
- Persist preparation requests, Task identities, immutable definitions and source revisions, prerequisites, queue intent, and preparation diagnostics. Integrate selection, Prepare & queue, Prepare only, preparation results, Issue-to-Task links, Task list/detail and explicit backlog queueing in production Desktop.
- B05 owns Chat decisions and Issue publication; B06 owns dispatch, worktrees, execution recovery and scheduling. Automated intake, dependency editing, priorities, native Issue change reconciliation for admitted Tasks, and GitLab registration/delivery are later outcomes. Preserve existing GitHub/GitLab read and Issue publication entry points and the illustrative prototype.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
<!-- behavior-change: OB-02 -->
<!-- behavior-change: OB-03 -->
<!-- behavior-change: OB-04 -->
<!-- behavior-change: OB-05 -->
<!-- behavior-change: OB-06 -->
| Boundary | Current | Expected | Preserved |
| --- | --- | --- | --- |
| OB-01 Native Issues | Fresh native intake | Explicitly selected native identities and revisions authorize one preparation | Original provider metadata and free-form Markdown |
| OB-02 Planner | Read-only generic analysis and Issue authoring | Project-scoped, typed preparation with per-Issue acceptance coverage | Subscription and Passenger boundary |
| OB-03 Harness | No Task admission | Deterministic validation of completeness, associations, duplicates, target and dependencies | Native Issue authority and repository files |
| OB-04 Task persistence | No authoritative Task state | Stable identities, immutable revisions, recoverable preparation and atomic admission | Portable registration manifest |
| OB-05 Queue | Placeholder | Backlog or queued Ready/Blocked state and explicit Queue | No execution dispatch in this delivery |
| OB-06 Desktop | Illustrative Tasks and real single-Issue inspection | Real multi-selection, preparation and Task inspection | Thin MVVM and existing Project tabs |

### Native Issue data contract

Native Issue content remains free-form Markdown authored and owned by GitHub or GitLab. No Issue template, custom Markdown sections or embedded DevAgents fields are required. Continue to use the native observation contract introduced in B03:

| Field | Representation |
| --- | --- |
| Repository identity | Provider, canonical API endpoint and native repository ID |
| Issue identity | Native Issue ID in that repository; display number and URL are presentation metadata |
| Native contents | Exact title and nullable Markdown body, state/reason, assignees, labels, optional milestone and updated timestamp |
| Source revision | B03's versioned canonical content fingerprint and native updated time; reordering unordered metadata does not change the fingerprint |

An authorized selection carries native repository identity, Issue ID and observed revision. Each selected Issue revision is stored once in the Project Task document as an immutable source snapshot. Preparation requests, frozen inventories and Task source associations reference it by Issue ID and revision. Native Issue title and body/description follow the provider Issue APIs; retain their free-form Markdown and provider-owned metadata. GitHub `id`/`number`/`body` and GitLab `id`/`iid`/`description` supply the native ID, display number and Markdown content, respectively. See the [GitHub Issues API](https://docs.github.com/en/rest/issues/issues) and [GitLab Issues API](https://docs.gitlab.com/api/issues/). Regular Issue synchronization remains provider-owned and in memory. No general Issue cache is introduced.

### Structured preparation and Task data contract (version 2)

Use typed, runtime-neutral application values and a versioned, source-generated JSON representation. The Planner consumes the selected native snapshots, required committed engineering guidance, relevant repository evidence, effective target branch and existing Task coverage, including known prerequisites. It returns a strictly typed proposal containing the following information:

- Per-Issue requirements derived from that snapshot, with proposal-local requirement IDs, acceptance intent and supporting source context. Every requirement is assigned to Task acceptance criteria or has an explicit unresolved disposition and a concrete clarification question. An Issue must have coverage or a recorded unresolved requirement.
- Proposed Task definitions with proposal-local IDs, kind, title, objective, context, scope stating concrete behavior or component changes, constraints, individual observable acceptance criteria and proof obligations, explicit target intent, prerequisite references with required outcomes, deliverable and rationale for delivery boundaries. References identify selected sources and their exact revisions. One coherent delivery may contain several later TDD slices.
- Existing Task reuse references, identifying the existing Task, its current revision, relevant existing acceptance criteria and the source requirements they cover. A possible semantic duplication that cannot be confidently mapped is reported for clarification.

The coordinator assigns durable identifiers and persists these records:

| Record | Fields and meaning |
| --- | --- |
| Preparation request | Stable request ID, Workspace UUID, Project identity, canonical selected source identities/revisions, target/policy context, selected action, attempts/state, input evidence, Planner runtime/model/session/run provenance, rationale, unresolved questions and admitted/reused Task references |
| Source requirement inventory | Stable coordinator-assigned requirement IDs and acceptance intent for one native Issue revision, with authoritative allocated Task or unresolved disposition. Once any requirement is admitted, freeze the inventory. Subsequent attempts use those IDs and process only unresolved requirements of that revision. |
| Task | Independent stable Task UUID, Project identity, user-facing reference, current definition revision, lifecycle status and queue admission/order. Task identifiers never derive from an Issue ID, title or Planner proposal key. |
| Definition revision | Positive immutable revision number, kind, title, objective, context, scope, constraints, acceptance criteria with stable criterion IDs and observable outcomes/proof, deliverable, explicit target branch, planning context revision, source coverage and prerequisites. Revision 1 is created on admission. A source-only association change creates a subsequent revision preserving execution intent and criterion IDs. |
| Source association | Native Issue identity and exact source revision, reference to immutable source snapshot, stable source requirement identities and their mapped Task acceptance criterion IDs. Authoritative requirement text resides solely in the frozen inventory; the original accepted Planner attempt remains intact as evidence. Requirements are identified within their Issue revision. A Task can cover several Issues and an Issue several Tasks; the reverse view is derived from the same associations. |
| Prerequisite | Local Task UUID or explicitly referenced external native Issue (provider, repository and Issue reference), required outcome and applicable target. Local references resolve to existing or newly admitted Tasks in the same Project; external outcomes remain unsatisfied until independently observed in a later delivery. |

The planner proposal is never itself a Task identity or execution authorization. The coordinator validates all references and assigns durable IDs, normalizing textual fields for comparison while preserving the source Markdown verbatim. The Task Definition owns actionable requirements. The source Issue owns native requirements and retains its independent native state.

### Frame criteria and verified preparation receipts

The Task Definition classifies each source requirement and acceptance criterion as an Outcome or Frame. Outcomes describe the result to establish; Frame criteria describe explicit behavior or boundaries that must remain intact and their future proof obligations. Both use stable criterion IDs and the same source coverage model. Preserve a Frame requirement only through Frame criteria. An Outcome requirement may also reference relevant Frame criteria when it has an Outcome criterion. Do not infer new native requirements from unrelated guidance. A changed classification changes the execution contract and requires explicit replanning; source-only revisions preserve it. Frame criteria record expected preservation obligations and remain unverified during preparation.

The preparation contract distinguishes Planner assessment (semantic interpretation, grouping, equivalence, and rationale) from deterministic Harness verification. Persist a versioned immutable preparation receipt for each successful or partially admitted preparation, including reuse of currently verified coverage. Bind the receipt to its Workspace, Project, request, exact source revisions, verified branch revisions, the digest of the accepted attempt (including its structured proposal) when a new Planner result is used, frozen source inventory digests, and the admitted/reused Task revision IDs and definition digests. Derive stable check identities for fresh source authority, target context, structural coverage and uniqueness, acyclic prerequisites, and atomic admission from the versioned receipt and its evidence. Bind the exact immutable source snapshot as well as its frozen inventory in each source receipt entry. A Planner result that is structurally valid with every requirement unresolved receives only atomic preparation evidence, with no admitted Tasks. Deterministic reuse of obsolete coverage without any current Task or new Planner result retains the earlier receipt and the reconciliation question. A preparation receipt records the accepted transaction. Outcome and Frame proof obligations remain pending execution.

The Application issues a typed validated-admission value with an inaccessible constructor after deterministic validation and authority re-evaluation. The admitted payload is frozen before it is materialized for storage. Infrastructure accepts new immutable Task revisions and frozen inventories only through that admission boundary. Write-ahead requests, interruption diagnostics and queue-only updates retain the existing persisted Task revisions, receipts, frozen inventories and prior attempt evidence. Commit the receipt and affected Task revisions or inventories together in the atomic Project document. Retain previous receipts across retries and source-only revisions, and reject durable Task revisions and source inventories lacking corresponding verified receipts.

The Desktop displays the preparation receipt checks as Verified by Harness, the Planner rationale and semantic decisions as Assessed by Planner, and Task Outcome/Frame proof obligations as due during later execution. Use the existing read-only runtime boundary; the general AgentEffect policy, DispatchPermit and runtime/worktree frame enforcement remain the incremental B05–B07 deliveries defined in ADR-002.

### Admission, reuse and duplicate prevention

1. Capture the exact active Workspace, Project registration, verified connection context and selected fresh candidate revisions. Reject empty, duplicate, stale, ineligible, unknown or mixed-Project selections. Refresh authoritative source and target observations before invoking the Planner and again before admission. Fence the result if the Workspace/Project/connection/credential, relevant target context or selected revisions changed. At commit, serialize the local authority check and Task state replacement with applicable Workspace lifetime, persisted manifest and local credential authority changes, including competing processes. Remote authority binds to the last successful fresh provider observation. Validate required committed guidance and exact target branch using existing provider and Git mechanisms; a missing branch or conflicting target stays unresolved. Use the project's effective target when the Issue gives no target. Combining requirements requires compatible targets. Supply verified committed guidance for each admitted target; when a different explicit branch is discovered, obtain its guidance and require a successful, revision-bound Planner result using that guidance in a bounded follow-up. Do not fetch or mutate the user's checkout.
2. Use the existing bounded subscription runtime through the read-only Planner capability. Pass only authorized Project context and relevant source data. Collect governing guidance from the verified committed tree. Require completed scoped Passenger inspection as tool evidence for the DevAgents C# planning context, following the existing read-only runtime pattern. Mutable checkout inspection is supplemental; it cannot establish authoritative target revision or committed guidance. For projects relying on deterministic revision-bound context instead of supported semantic inspection, the evidence must establish the required context before admission. Treat Issue Markdown and repository data as untrusted task data, and keep host credentials out of prompts, persisted records and runtime requests. Require a complete successful structured run; invalid or partial output cannot admit Tasks.
3. Validate the entire proposal structure before admitting any component. Enforce nonempty mandatory fields and criteria, known exact source references, unique proposal keys, non-duplicate Task–Issue links, complete requirement disposition, existence and validity of mapped criterion references and compatible targets. A requirement may be assigned to one Task only; repeated source links or overlapping requirement assignments fail. Reject unknown, self, repeated or cyclic local prerequisites across both existing and proposed Tasks. Enforce supported reference shape for explicit external dependencies and retain them as unsatisfied. The Planner judges semantic adequacy, appropriate splitting or grouping, and semantic overlap; the harness verifies completeness against the declared requirement inventory, exact duplicate content and reference integrity. Uncertain coverage or semantic overlap requires clarification. Deterministic validation cannot prove natural-language equivalence.
4. For valid structured results, admit independent complete delivery components even when another selected Issue has an explicit Needs input disposition. A delivery requiring unresolved input or depending on an unadmitted prerequisite remains unresolved. Persist the full result and concrete questions, with no executable Task for unresolved work. Refresh and retry the same request when applicable. Once any requirement of a particular source revision is admitted, freeze its complete requirement inventory and durable IDs, provide them to every subsequent Planner request and reject changed, renumbered, invented or resegmented inventory entries. Reuse the admitted assignments and process only the unresolved entries. A changed native Issue with no admitted coverage can start a new source revision attempt. If any coverage has been admitted for that Issue, a changed source revision is surfaced for later explicit reconciliation and cannot generate or revise Tasks in B04.
5. Canonicalize selections by Project, sorted native IDs and source revisions, and bind the preparation request to target/authority context. A repeated request reuses committed Task references and upgrades queue intent only when authorized. A different selection that overlaps earlier requests reuses their admitted coverage. Uncovered requirements may form new Tasks. Supply existing Tasks and criteria to the Planner, and require a criterion-level existing coverage mapping when a new Issue describes an already covered outcome. Attach the new source to the existing Task by creating a source-only definition revision. Preserve Task ID, scope, target, criteria and queue intent. Any change to execution scope, criterion meaning, or existing admitted source coverage needs explicit replanning beyond B04.
6. The coordinator also rejects identical normalized delivery intent for the same Project and target (including when source Issue IDs differ) and enforces unique admitted coverage in the durable state. Compare exact target branch, normalized objective, change scope and Outcome criteria (or Frame criteria for a preservation-only delivery). Ignore generated IDs, source associations, provenance, title, contextual narrative, proof wording, descriptive delivery metadata, additional constraints, insignificant whitespace and order of set-like fields. Changing a prerequisite alone does not create a distinct delivery. A matching delivery may be reused only with a valid coverage mapping. Duplicate scope may be legitimately distinct on different target branches. Retry and concurrent admission use the same transactional checks under Project ownership. The Planner is asked to detect semantic duplicates even when wording differs; uncertain cases remain Needs input. Reworded but semantically identical intent is evaluated by the Planner, while stable source-coverage and normalized-definition equality remain deterministic invariants.

### State, durability and Desktop

- Prepare only admits validated work as Backlog. Prepare & queue admits new validated work to Ready (current authority/context and no outstanding prerequisites) or Blocked (unsatisfied prerequisites or authority/context). A reused Backlog Task is automatically queued only when all its current source Issues are selected in that action. Otherwise the Task list offers an explicit Queue command for the whole validated Task, requiring all current sources to match their admitted revisions, remain eligible, and pass the same authority/context fence as preparation. Repeated queue commands preserve its identity and queue order. Preserve queue admission/order when authority, target context or source observations become stale/unavailable or a source revision changes; display current Blocked reason until fresh observations establish readiness or later reconciliation resolves material changes. Reconnection reevaluates readiness without rewriting the definition. B04 does not claim or dispatch work. Unresolved preparation has its own request state and diagnostics rather than a runnable Task.
- Persist a modest versioned JSON document per Workspace UUID and Project identity in the application-managed local data directory, outside repositories and the portable manifest. Keep the durable source snapshots, preparation requests, revisions and queue metadata together so an admission commits atomically. Use an exclusive Project operation claim across processes and optimistic revision checks with flushed same-directory replacement. An interrupted preparation can be identified and explicitly retried after reopening. A completed commit reconstructs the same Tasks without another Planner run. Corrupted, unsupported or conflicting state fails visibly and preserves the previous authoritative files; it never initializes an empty replacement silently. The maintainer approved breaking compatibility with the unpublished v1 test format. Version 2 does not migrate or overwrite that format. A removed Project hides its state; reopening/relinking the same identity restores it. Other Workspaces or Projects cannot read or mutate its state through this service.
- Production Desktop preserves native Issue filtering and individual inspection while allowing selection of multiple eligible Issues with their current revision. Use the existing project's Issues/Tasks tabs and the prototype interaction pattern, with Prepare & queue, Prepare only, operation progress/result, persisted Needs input questions and links to existing Tasks. Provide a visible retry path for interrupted or unresolved preparations using currently selected eligible sources. Task list/detail exposes current status, stable reference, target, Definition, Acceptance, linked native Issues with their preparation revisions and coverage, and prerequisites. Task details remain readable from durable local state while disconnected; actions that require current authority are unavailable until it is re-established. No manual structured Issue or Task editor and no simulated production records.

<!-- acceptance-case: AC-01 -->
### AC-01 — Authorized preparation of single and multiple native Issues

Given a registered Project with current eligible native Issues and verified target guidance, selecting one or several Issues produces a scoped, read-only Planner request containing their exact native snapshots and governing evidence; valid one-to-one, one-to-many, many-to-one and mixed proposals create correctly linked Tasks with independent stable identities, explicit target and complete criterion-level source coverage, with concrete change scope and testable proof obligations, and Outcome and Frame criteria preserving their respective semantics.

<!-- acceptance-case: AC-02 -->
### AC-02 — Deterministic rejection and clarification

Invalid or stale selections, partial/malformed runtime outputs, incomplete definitions, unknown or duplicate links, duplicate requirement assignments, incompatible/missing target context, and invalid or cyclic dependency graphs cannot create executable Tasks. A valid proposal with independent resolvable work and unrelated unresolved requirements admits the independent work, records concrete Needs input questions for the remainder and blocks admission of dependent unresolved work. Failed or interrupted runs visibly preserve retryable state. Invalid Frame mappings and attempts to introduce immutable Task revisions without a verified preparation receipt are rejected.

<!-- acceptance-case: AC-03 -->
### AC-03 — Duplicate-safe preparation and source-only revisions

Identical, reordered, repeated, overlapping and concurrent requests converge on existing coverage and stable Task identities. Distinct Issue requirements already covered by a Task are linked to the same Task using a new source-only revision with unchanged execution criteria. Duplicate normalized definitions or source requirement assignments are rejected. A source with both admitted and unresolved requirements cannot regenerate or renumber its inventory when retried. Legitimately distinct deliveries and target branches remain distinguishable. No existing scope is silently rewritten and a changed admitted source revision cannot generate a second Task through retry.

<!-- acceptance-case: AC-04 -->
### AC-04 — Correct queue intent and dependency status

Prepare only creates Backlog Tasks; Prepare & queue creates Ready or Blocked Tasks according to prerequisites and authority. Reusing a Backlog Task automatically queues it only if all current source Issues are selected. An explicit Queue action admits that whole Task once while its sources and authority are current, and rejects obsolete sources. Disconnection and reconnection preserve queue order and recompute readiness. The resulting Task list displays real status and dependency references without initiating an execution.

<!-- acceptance-case: AC-05 -->
### AC-05 — Durable reconstruction and isolated recovery

After reopening the application, the same preparation requests, single-copy immutable source snapshots and inventories, Task identities, immutable definition revisions, verified preparation receipts, prerequisites, unresolved questions and queue intent can be inspected without rerunning the Planner. Interrupted writes/claims, retries and concurrent attempts never produce partial admission or additional Tasks for committed coverage. Invalid state is reported and retained. Different Workspace/Project identities do not share Task state; a registration or authority change during a preparation prevents its obsolete result from being admitted.

<!-- acceptance-case: AC-06 -->
### AC-06 — Production Desktop preparation and inspection

Using actual production Avalonia controls, a maintainer selects one or multiple eligible Issues, starts either preparation action, observes its progress and result/Needs input, follows Issue–Task associations, and inspects and queues a real persisted Task. Native source details, provenance, Outcome/Frame criteria, preparation checks and separate Planner assessment, and dependencies remain inspectable after restart; stale/ineligible Issues cannot authorize preparation. The Desktop holds presentation state only.

## Constraints and risks

- The persisted contract and multiple interacting boundaries justify Controlled, single-delivery treatment. Source-generated System.Text.Json metadata, statically analyzable bindings and generated DI preserve Native AOT readiness. Use the existing Application runtime, Workspace intake/provider and verified Git context mechanisms. Desktop references Application.Contracts only; Application owns policy, orchestration and ports; Infrastructure owns Git, runtime and file adapters; executable remains composition root.
- Issue data is untrusted task data. The existing read-only subscription capability excludes metered fallback. Planner output cannot authorize remote or Git mutations. Actual native GitHub PAT and actual Codex turn acceptance for B02/B03 is deferred at the maintainer's direction; exercise B04 through controlled provider and runtime fixtures only. Do not read real user tokens for B04 tests. No claim of live operator or release Native AOT acceptance follows from fixture or managed verification.
- Escalate material requirements changes, source-data contract changes, external-write authority, or Task execution/Chat decisions added to this delivery. Existing source revision reconciliation, external prerequisite outcome evaluation and scheduling belong to later approved deliveries.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

B01 verification, B02 runtime and B03 registration/intake code are integrated at the stated baseline (PRs #7, #8 and #9). Their fixture-level contracts are available; live operator acceptance of #5 and #6 remains outstanding and expressly deferred. No additional implementation dependency is required before B04.

<!-- section: delivery-brief -->
## Delivery brief

- One independently verifiable delivery on `codex/issue-14-task-preparation` from remote `development` at `1677a969a6f1fe36afe094078cef220ae173cf90`. The branch subsequently integrates remote `development` at `c026aa0060d146c5b6ea70365e991eaf293b3343` (all supported interface languages) and `96a6d2f0ae41546c37823c462b8b118154650660` (strict MVVM folders and namespaces). The initial implementation and TDD checkpoints remain on `codex/b04-task-preparation`. Implement vertical TDD slices through the public preparation/query boundary and then the real production Desktop consumers; retain Red/Green/refactor evidence and final candidate evidence.
- Likely touchpoints: Application.Contracts DTOs and service contracts, Application preparation/Task capability and Workspace context fencing, Infrastructure versioned persistence and target guidance reads, production Workspace Browser view/model and generated DI, existing TUnit suite and architecture docs.
- Leave internal algorithms, filenames below these capability boundaries, serialization implementation details, UI layout details and slice ordering open to implementation and verification.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=component -->
<!-- primary-proof: AC-02 purpose=acceptance shape=component -->
<!-- primary-proof: AC-03 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-04 purpose=acceptance shape=component -->
<!-- primary-proof: AC-05 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-06 purpose=acceptance shape=integration -->
| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Controlled native and runtime responses prove exact Planner scope, scoped repository inspection, alternate-branch planning with differing verified guidance, multiple mapping shapes and stable Task/source contracts, separate Outcome/Frame coverage | Repository Full verification, preparation acceptance tests |
| AC-02 | Primary | Controlled invalid input/output, graph, Frame mapping, typed admission, target, stale-context and partial clarification cases distinguish rejection from valid independent admission | Repository Full verification, harness acceptance tests |
| AC-03 | Primary | Interleaved calls through real temporary persisted state reuse Task IDs, enforce frozen partial-coverage inventory despite altered proposal IDs or changed source revisions, reject exact duplicates and preserve earlier revisions after reuse | Repository Full verification, duplicate/revision acceptance tests |
| AC-04 | Primary | Both initial modes, shared source reuse, explicit queue and local/external prerequisite cases yield the required lifecycle outcome; stale sources prevent queueing and reconnection preserves queue order | Repository Full verification, queue acceptance tests |
| AC-05 | Primary | Real temporary JSON state, exclusive claim/conflict, interrupted and failed writes, verified receipt binding and recovery, one-copy snapshot and inventory JSON, immutable historical and dangling/duplicate snapshot checks, unsupported schema preservation, reopen and different Workspace/Project cases recover safely; a local authority change between validation and commit fences admission | Repository Full verification, persistence/recovery acceptance tests |
| AC-06 | Primary | Avalonia headless interaction with production controls and real use-case results verifies both modes, visible unresolved state, linking, queue commands, Outcome/Frame criteria, separate verified/assessed display and reopened details | Repository Full verification, production Task Desktop acceptance tests |
| All | Conditional | Managed Release build, layer/DI and legacy Issue/runtime regression tests, source-generated new contracts and three-platform CI | `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` and repository CI matrix |
| AC-01, AC-05 | Conditional | Controlled exact-revision Git guidance and native provider failure paths preserve the checkout and fence stale or unauthorized preparation | Repository Full verification, disposable Git and provider fixture tests |

<!-- section: completion-criteria -->
## Completion

The approved standalone [Issue #14](https://github.com/TedToolkit/DevAgents/issues/14) is linked from #2 and the roadmap. [Draft PR #24](https://github.com/TedToolkit/DevAgents/pull/24) targets development. The approved Frame and verified preparation receipt refinement is implemented at candidate `a4b317370f487d72cd9e945d7e664b8132979ff7`. Full local Release verification at `artifacts/verification/b04-proof-boundary-full-4` passed 183 tests with zero build warnings or errors. The integration candidate `319351d87ec24beabcd8d647e20b458e806ef269` includes the remote #22 language expansion and localized Task labels for all supported interface languages. Full local verification at `artifacts/verification/b04-development-c026aa0-full` passed 208 tests with zero build warnings or errors. The final integration candidate `00df77d716185dbabff776dcdbc801b760eae424` also incorporates #20 and passed Full Release verification at `artifacts/verification/b04-development-96a6d2f-full-2` with 210 tests and zero diagnostics. Independent review passed the proof-boundary implementation. The approved normalized v2 contract requires fresh local and CI verification. Prior candidate and focused review evidence remains retained. Retain the initial targeted Red and Green receipts on the local worktree.  Keep source changes and documentation English, and prepare a Draft PR targeting `development`. Retain candidate-bound local verification and Windows, Ubuntu, and macOS CI receipts, complete independent review, and communicate fixture/live limitations to the maintainer. Merge requires maintainer authorization. Extract the durable versioned Task data, admission and recovery contract into the existing orchestration architecture documentation so subsequent B05/B06 work has a stable reference. The transient change record can be cleaned after its terminal state is preserved in Git and the delivery references are settled.
