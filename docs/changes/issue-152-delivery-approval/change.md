# Try a Task before delivery

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: draft -->
<!-- delivery-shape: single -->

- Priority: Unknown
<!-- approval-source: none -->
<!-- candidate-binding: none -->

<!-- section: goal-rationale -->
## Goal and rationale

[Issue #152](https://github.com/TedToolkit/DevAgents/issues/152) lets the owner try a local candidate and request corrections before the first publication. Today even the initial draft can publish work before the owner sees it.

<!-- section: scope -->
## Scope and non-goals

Project default (off), Task override, local previews, owner decision and rework. Preserve existing delivery policies, verification and internal checkpoint commits. Defer rich feedback composition until #139 merges and reuse its input and annotation controls. No parallel editor, automatic execution or new publication authority.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
| ID | Observable boundary | Current | Expected | Preserved |
| --- | --- | --- | --- | --- |
| OB-01 | Task Delivery | Draft or direct delivery can proceed automatically | With approval enabled, show a local candidate and wait for an explicit decision before publication | Automatic delivery when off |

<!-- acceptance-case: AC-01 -->
### AC-01 — Only the owner-approved candidate proceeds

```gherkin
Scenario: Try and revise a local build
  Given a Task inherits required approval at first start
  When the owner tries the reviewed candidate and requests changes
  Then the revised Task returns for fresh approval without publishing either version
```

## Constraints and risks

Freeze the inherited choice on first start. Preserve pending decisions across restarts. Check the candidate and target before delivery, invalidate approval on rework or rebase, and keep existing capability checks. Acknowledging artifacts never authorizes publication. Launch only on explicit user action and validate artifact ownership, paths and identity. Missing or stale builds must fail closed.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->
Development baseline e68b775b. The owner requested this draft and implementation on #152 in chat. Rich input integration can follow #139 independently.

<!-- section: delivery-brief -->
## Delivery brief

Keep policy and state transitions in Application, local artifact handling in Infrastructure, and commands and previews in Desktop. Show screenshots and copyable examples where available even when approval is off.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=integration -->
| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Direct and PR delivery produce no writes while waiting and reject stale approval | Run `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` |
| AC-01 | Conditional | Only the selected candidate launches | Try two Task builds, then remove one and check the fallback. Inspect a UI screenshot and copy an API example. |

<!-- section: completion-criteria -->
## Completion

Verify inheritance, both overrides, restart, one feedback batch, new candidate, approval, automatic delivery and preview isolation. Update product documentation and review the final diff before marking ready.
