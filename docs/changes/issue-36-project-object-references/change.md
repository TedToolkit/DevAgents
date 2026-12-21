# Establish typed Project object references

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: implemented -->
<!-- delivery-shape: single -->

- Source: [Issue #36](https://github.com/TedToolkit/DevAgents/issues/36), approved [product design](../../product/design.md) and [Project object identities](../../architecture/project-task-orchestration.md#project-object-identities), submitted in [PR #39](https://github.com/TedToolkit/DevAgents/pull/39).
- Baseline: `f3e9774c4d24f1e1f555d6df8001daa6765aef4c`.
<!-- approval-source: maintainer 2026-12-21 selected & as the Task prefix, approved the Issue, Task and Review design, and explicitly requested a documentation PR and the start of Issue #36 implementation -->
<!-- candidate-binding: commit:5911f270cd319435b43eea1cb49b88d580e86406 -->

<!-- section: goal-rationale -->
## Goal and rationale

Establish the common reference grammar and show admitted Tasks using the approved `&` prefix. This checkpoint supplies a reference value for the other Issue #36 deliveries while existing B04 state remains readable.

<!-- section: scope -->
## Scope and non-goals

- Typed unqualified Project object references for Issue, Task and Review, canonical formatting and parsing, use of the Task reference in production and prototype Task presentation.
- Persisted B04 Task UUIDs, numbered Task sequences, existing receipts, provider identities, and the authorized Task preparation workflow remain compatible at this checkpoint.
- Durable integer identity migration, local Issue and Review record allocation, Issue Definition generation and persistence, definition-backed Task planning, qualified resolution and the Issue detail and conversation workflow remain part of #36's subsequent implementation.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
| ID | Observable boundary | Current | Expected | Preserved |
| --- | --- | --- | --- | --- |
| OB-01 | Object reference and admitted Task display | Task references use `T-1`; there is no common typed local reference grammar. | Canonical positive integer references use `#`, `&` and `!` for Issue, Task and Review. An admitted existing or new Task uses its existing number with `&`. | The persisted Task payload, number, coverage and preparation receipts remain compatible. |

<!-- acceptance-case: AC-01 -->
### AC-01 — Typed local references

```gherkin
Scenario: Render and parse a Project object reference
  Given an Issue, Task, and Review each use local number 1
  When the references are formatted and parsed within the owning Project
  Then the values round-trip as distinct #1, &1, and !1 references
  And an admitted Task with number 2 is displayed as &2
  And invalid values and qualified references are rejected by the unqualified parser
```

## Constraints and risks

The integer number range matches existing B04 Task display numbers. Parsing uses invariant positive decimal numbers, rejects malformed and overflow inputs, and preserves object kind. Project resolution and native mappings belong to Application. No persisted schema change is introduced in this checkpoint.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

The approved architecture and integrated B04 Task preparation are sufficient for this checkpoint. Its production reference property already feeds the Task views.

<!-- section: delivery-brief -->
## Delivery brief

The checkpoint is implemented in Application.Contracts, existing Task presentation and the Task admission regression test. It is the first independently verifiable increment of #36.

Subsequent integration must coordinate with [#35](https://github.com/TedToolkit/DevAgents/issues/35) for repository-local authoritative Project state and migration, and [#34](https://github.com/TedToolkit/DevAgents/issues/34) for Issue-scoped Chat, clarification and revision decisions. Retain the stable native mapping and immutable B04 receipts. Use these shared contracts for the remaining #36 acceptance criteria, without introducing a competing persistence or conversation coordinator. Coordinate native platform support with #28 and #30.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=component -->
| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | The three reference kinds and their numbers round-trip, invalid input is rejected, and admitted Tasks use `&1`, `&2`. | `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` |
| AC-01 | Conditional | Existing state, admission and Desktop workflows continue to pass. | Full Release suite and repository formatting gates. |

<!-- section: completion-criteria -->
## Completion

The production regression failed with expected `&1` and actual `T-1` at `artifacts/verification/issue36-reference-red-confirmed`. The reference contract passed 18 tests at `artifacts/verification/issue36-reference-contract-2`. Candidate `5911f27` passed Full Release verification with 254 tests, zero failures and zero build diagnostics at `artifacts/verification/issue36-reference-full`. Whitespace and style checks passed. Independent review of `f3e9774..5911f27` found no blocking code, test or verification issues and confirmed the production Task display and B04 compatibility. Issue #36 remains open for its remaining acceptance outcomes and the integrated proof of the complete feature.

## Integrated Issue #36 implementation

The maintainer authorized completion of [#36](https://github.com/TedToolkit/DevAgents/issues/36), coordination with [#34](https://github.com/TedToolkit/DevAgents/issues/34) and [#35](https://github.com/TedToolkit/DevAgents/issues/35), full verification and an implementation pull request. The integrated code candidate is `8579f0feeec3b85c909a9c9c5a4bd728a50a792a`.

| Acceptance | Delivered behavior and evidence |
| --- | --- |
| AC-01 | `#n`, `&n` and `!n` are independent permanent Project-scoped sequences; complete synchronization persists Issue mappings, and managed state checks the active checkout identity under its claim. `ProjectObjectReferenceTests`, `ManagedIssueTests`, and `WorkspaceManifestTests` cover identity grammar, allocation, restart, and relink. |
| AC-02 | Production Issue detail exposes original native content, author, labels, discussion, definition history, linked Task acceptance coverage, preparation controls and scoped Chat. `IssueDesktopTests` exercises the actual views and commands. |
| AC-03 | Managed Issue analysis creates validated immutable definitions, retains source and discussion evidence and provenance, and handles clarification, reanalysis and stale observations. `ManagedIssueTests`, typed provider tests and `ChatServiceTests` exercise the source and authorization boundaries. |
| AC-04 | Task preparation analyzes missing definitions, consumes exact requirements and definition revisions, reuses coverage, permits independent identified work, and fences stale analysis at admission, readiness and approval. `IssueDefinitionPlanningTests` and existing B04/B05 regressions verify those flows. |
| AC-05 | B04 Task IDs migrate from display numbers, retaining historical UUID interpretation, frozen evidence and backup bytes. The common resolver supports local and qualified references in the UI, Chat and CLI. `B04CompatibilityTests`, `ProjectObjectResolverTests` and relink tests verify persisted compatibility. |
| AC-06 | Independent Review records retain native PR/MR mappings, local numeric IDs and candidate history. `ManagedIssueTests` verifies independent Review allocation and observation. Collaborator review execution and publication remain later delivery scope. |

The code incorporates the approved design from PR #39, the repository-local state changes from #35 / PR #38 at `6ab8468`, the Desktop Chat changes from #34 / PR #40 at `096f85e`, and the integrated GitLab foundation from #41. Independent implementation review identified corrections to partial planning, historical inventory import, scoped approval, discussion freshness and relink authority; the corresponding regression tests pass. The final Windows Release suite at `artifacts/verification/issue36-delivery-full-3` passed all 382 tests with zero failures, skips, warnings and errors. Both repository whitespace and style gates passed. The implementation PR targets `development` as a draft for coordination with the two open dependency pull requests. Cross-platform verification is covered by repository CI.

## Final integrated baseline and verification

The maintainer approved coordination and merging in the order #44 (Connection management), #40 (Issue-scoped Chat), #38 (repository-local Project state), then #45 (managed Issues and Project object references). The first three dependencies have merged into `development` as `47e4d80`, `4661436`, and `e0fe987`, respectively. This branch records the exact integrated repository-local baseline and preserves the independently allocated identities, repository-local conversation state, migration evidence, pending native publication intent, and checkout ownership fences.

The CI follow-up isolated shared native protocol fixtures, used canonical trusted relink receipt paths on macOS, waited for the initial background Connection refresh before arranging the cross-workspace rotation test, and retried transient Windows publish-stage file locks within a bounded cleanup window. Windows package publication and smoke extraction passed, including cleanup after a deliberately held file handle.

The integrated code candidate `fb2dc0eff98c1214b2a0126d624ee2b9763a28c3` passed the full Windows Release verification (411 passed, zero failures or skips) at `artifacts/verification/issue36-final-rotation-full`, and both repository formatting gates passed. Cross-platform CI is the remaining merge gate for PR #45.
