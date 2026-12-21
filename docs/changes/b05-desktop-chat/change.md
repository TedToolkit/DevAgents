# Route human decisions and issue publication through Desktop Chat

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: candidate-ready -->
<!-- delivery-shape: single -->

- Priority: P0
- Source: [Issue #34](https://github.com/TedToolkit/DevAgents/issues/34), B05 in the [development roadmap](../../development-plan.md), [checkpoint #2](https://github.com/TedToolkit/DevAgents/issues/2).
- Baseline: `development` at `6332184cced9474e1154954c751c5b932e97dd51`.
- Implementation integration baseline: `081715d6378dc7302d5a172cf58e260dfaf95507` (includes #32 logging and #33 release automation), followed by `b92ccc7` (#41 GitLab registration and synchronization).
- Governing records: [product design](../../product/design.md), [engineering principles](../../principles/README.md), [orchestration architecture](../../architecture/project-task-orchestration.md), [ADR-002](../../adr/ADR-002-agent-behavior-constraints.md).
<!-- approval-source: maintainer 2026-12-21: approved explicit Desktop decision-card authority, immutable same-ID Task revisions with B04 verification, and operation-sensitive revision invalidation; delegated remaining design decisions and requested proceeding to a visible implementation. Independently reviewed amendment SHA256 9FF4D15D39C07B72BCE6C8C136E91881E5C872B73F09AB0C5856DBE724FD4579. Issue #34 published. -->
<!-- candidate-binding: commit:c48ae5fc697601b01336f8348c4faf57403aa39a -->

<!-- section: goal-rationale -->
## Goal and rationale

The maintainer can use the production Desktop conversation to guide work, resolve blocked preparation, revise Task Definitions, and review and authorize native Issue publication. The current Chat clears its last response on context change and its Issue action publishes immediately. B05 establishes a durable, deterministic decision boundary for the subsequent bootstrap workflow.

<!-- section: scope -->
## Scope

- Project and Task conversations, with preparation requests routed to their owning Project and identified in Chat. Maintain scoped message and run provenance, proposal history and pending decisions. Display an aggregate of pending decisions for accessible managed Projects and route to the owning conversation.
- One application-wide interactive Agent slot, independent of B04 preparation and future background Task limits, using the existing subscription/runtime gate. Deterministic queries, decisions and publication consume no Agent capacity. Waiting, cancellation, failed and interrupted turns have actionable outcomes; completed scoped messages and proposals survive reopening. No voice input or new local IPC transport.
- Resolve B04 `Needs input` by recording owner clarification tied to the particular preparation, questions and frozen source revisions, and retrying the existing Planner/admission path. The clarification is part of the attempt evidence. A material revision of an admitted, undispatched Task requires an agent-authored complete definition proposal, a card approval and a validated atomic append under the same Task ID. Keep the same source requirements and target branch; validate criterion coverage, uniqueness, prerequisites, proof obligations and current target commit. Retain prior immutable definitions, receipts, queue intent and source snapshots. Changes to native Issue requirements remain pending for later source reconciliation.
- Create or revise local Issue proposals from natural language in the registered destination Project. The agent can suggest reusing an observed existing Issue. Preview the exact native title and Markdown, including any deterministic hidden marker, before approval. The host owns duplicate checks, provider writes and native result mapping. Initial publication uses the registered GitHub path and host Connection authority. Preserve legacy inspection and analysis for both providers. A CLI or other external Issue request cannot authorize publication; legacy create commands return an actionable pending proposal for a registered destination where available, or report the required registration/Desktop decision. No new MCP server, automatic publication, native Issue edit/comment, cross-project publication, execution-stage dispatch, worktrees, candidate delivery or merge.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
| Boundary | Current | Expected | Preserved |
| --- | --- | --- | --- |
| OB-01 | One transient Chat response, immediate Issue creation, preparation Retry without clarification | Scoped conversations, durable revision-bound proposals, deterministic owner decisions and recovery | B04 native Issue authority, normalized state and read-only runtime boundaries |

The card's explicit Approve action is the only source of a human approval. An Application-owned receipt with an inaccessible constructor binds the workspace, native project identity, proposal ID and revision, exact payload digest, effect, destination and operation-specific governing context. Task revision binds the existing Task revision, source revisions, effective Connection authority and verified target commit. Issue publication binds the exact final title and Markdown, destination, referenced Task/native Issue revisions and committed guidance content digests actually included in the authoring context, and effective Connection authority. Unrelated target commits do not invalidate it. The host determines drift from those explicit inputs. A revoked or replaced decision, changed bound input or scope mismatch blocks the old decision. Refreshing a view or reopening changes no authority by itself. If authority cannot be re-established, require a new decision. The trusted Application issues and validates receipts; Desktop passes decision identity and expected revision. Agent text, CLI/MCP requests and repository data cannot sign them. Read-only agent capabilities and host-only writes are disjoint; policy defaults to deny and intersects stage, project policy and approved effects. B05 applies Ask for approval for native Issue publication; unsupported effects stay denied. No DispatchPermit or background scheduling changes beyond distinguishing interactive and background use.

Decisions have durable pending, rejected, superseded/stale and approved states, with publication result or explicit reconciliation state. Revision produces a new immutable proposal version. A repeated decision is idempotent. The material Task append requires a separate approval-backed verified admission binding the approval identity/digest, previous and new definition digests, immutable source/requirement allocation, target commit and attempt. Persist it atomically with the new Task revision and reconcile a repeated approval against that evidence. Keep ordinary B04 source-only admission intact. Persist intent before remote mutation and reconcile any potentially sent operation by its exact operation marker and native Issue identity, including closed Issues, before retry. A provider-confirmed non-mutation may reuse an unchanged current approval; a user rejection never authorizes retry. An ambiguous result without conclusive reconciliation remains visible and cannot issue another POST automatically. Preserve the original goal-marker duplicate check and separate exact operation reconciliation from semantic duplicate assessment. Never persist or disclose raw credentials or credential-derived values that enable their recovery. Keep B04 v2 files and receipt digests compatible, including older attempts. Corrupt or unsupported data fails visibly.

<!-- acceptance-case: AC-01 -->
### AC-01 — Scoped interactive Chat

The production Chat sends scoped requests through the read-only Harness, records owner/agent messages and run references, restores them after navigation/reopen, and displays single-slot occupancy and waiting/failure outcomes. Concurrent interactive requests are bounded globally and share subscription eligibility with preparation without consuming background slots.

<!-- acceptance-case: AC-02 -->
### AC-02 — Owner decision authority

The exact current proposed payload and destination are visible. Only a trusted card command creates a receipt. Rejection, revision, expiry by material context drift or unauthorized effect prevents the mutation. Repeated and concurrent decisions converge and retain history, with verified host checks separate from AI assessment.

<!-- acceptance-case: AC-03 -->
### AC-03 — Clarification and immutable Task revision

A current unresolved preparation receives explicit owner guidance and resumes its original request without duplicate Tasks or changed frozen inventories. An approved valid definition revision appends under its original Task ID with proof and approval provenance; stale, unapproved, duplicate, invalid or changed-source candidates leave the Task unchanged. Old v2 documents reopen with original receipt validity.

<!-- acceptance-case: AC-04 -->
### AC-04 — Authorized Issue publication

Generate, inspect, revise, approve or reject a native Issue proposal through Chat. Publish exact approved content through the registered provider using the verified host Connection. Duplicate objectives and repeated/ambiguous operations reconcile to a single native reference or a visible unresolved state. Legacy entry points cannot bypass the card approval and retain read-only behavior.

## Constraints and risks

- Application.Contracts remains the sole Desktop dependency. Business state, trust decisions and orchestration belong to Application. Infrastructure owns source-generated file persistence and typed provider integration. Existing C# architecture, LGPL headers, MVVM structure, localization, AOT readiness and subscription-only usage remain applicable.
- Coordinate provider and Connection integration with #28 and #30 using registered native identity and current connection authority. Do not redefine registration, the application Connection catalog or its migration. Capture only opaque non-secret context in durable records. Keep existing per-Project locking and atomic writes for Task state; serialize publication attempts and reconcile native writes before repeating them.
- Live operator acceptance of #5/#6 and the reported GUI crash diagnosis are deferred. Controlled provider/runtime fixtures and actual Avalonia headless controls provide B05 evidence. Escalate a need to alter native issue authority, enable automatic remote publication, broaden Task revision scope or implement dispatch/execution behavior.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

The integrated baseline contains B01–B04 incrementally delivered contracts, including B04 v2 Task evidence from #24. No unintegrated delivery is required. Real account and GUI diagnosis are independently deferred by the maintainer.

<!-- section: delivery-brief -->
## Delivery brief

Use one B05 branch and Draft PR. Extend the existing production Chat and registered Project authority, add minimal scoped decision records and policy, route the existing Issue entry points, and reuse B04 validation for clarification and revision. Implement using targeted TDD and controlled fixtures. Extract durable data lifecycle and authority rules to the orchestration architecture and update the roadmap. Private implementation shape and test placement remain open.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=component -->
<!-- primary-proof: AC-02 purpose=acceptance shape=component -->
<!-- primary-proof: AC-03 purpose=acceptance shape=component -->
<!-- primary-proof: AC-04 purpose=acceptance shape=component -->
| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Real scoped Chat interaction, persistence, capacity and cancellation through controlled runtime | `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` |
| AC-02 | Primary | Exact card decision, reject/stale/refused effects and repeated/concurrent decisions | Same verification entry point |
| AC-03 | Primary | Clarification consumed with provenance and valid same-ID revision appended through approval; invalid/stale proposals rejected; v2 compatibility | Same verification entry point |
| AC-04 | Primary | Exact native payload, host authority, duplicate convergence, restart/ambiguous outcome, and legacy no-bypass behavior | Same verification entry point |
| AC-01–04 | Conditional | Desktop actual control bindings, controlled HTTP and file reopen boundaries, architecture tests, full regression, formatting and Windows/Ubuntu/macOS CI | Full verification, `dotnet format whitespace` and `dotnet format style` checks on `TedToolkit.DevAgents.slnx` |

<!-- section: completion-criteria -->
## Completion

All acceptance and conditional gates must pass for the exact PR candidate. Independent design and implementation review are recorded, documentation describes the governing behavior, and the maintainer receives the visible worktree, [PR #40](https://github.com/TedToolkit/DevAgents/pull/40), and verification evidence. The maintainer authorized squash integration after behavior-preserving simplification and regression verification on 2026-12-21.

The live registered GitHub Issue read and official Codex account, model, tool, and quota discovery succeeded. The subscription-only runtime policy correctly blocked a real Agent turn because the native account reported available paid credits without a confirmed zero spend cap. The maintainer retained that policy and explicitly deferred real Codex conversation and GitHub Issue creation acceptance for this integration. The controlled Desktop-to-Application journey and typed provider checks remain the B05 acceptance evidence; PR #40 records the exact candidate and verification results.
