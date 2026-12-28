# Try a Task before delivery

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: behavior-change -->
<!-- change-status: in-progress -->
<!-- delivery-shape: single -->

- Priority: Unknown
<!-- approval-source: Owner requested implementation of #152 and a draft PR in the originating conversation. -->
<!-- candidate-binding: none -->

<!-- section: goal-rationale -->
## Goal and rationale

[Issue #152](https://github.com/TedToolkit/DevAgents/issues/152) lets the owner try a local candidate and request corrections before the first publication. Today even the initial draft can publish work before the owner sees it.

<!-- section: scope -->
## Scope and non-goals

Project default (off), Task override, local previews, owner decision and rework. Preserve existing delivery policies, verification and internal checkpoint commits. Reuse #139 for dictation, expanded editing, images and region annotations. No parallel editor, automatic execution or new publication authority.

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

<!-- acceptance-case: AC-02 -->
### AC-02 — Snapshot the Task choice

```gherkin
Scenario: Snapshot the Task choice
  Given either Project default and a Task override or reset
  When the Project setting changes and the app restarts
  Then only unstarted inheriting Tasks follow the change and both views identify the effective source
```

<!-- acceptance-case: AC-03 -->
### AC-03 — Publish the approved version once

```gherkin
Scenario: Publish the approved version once
  Given a Task awaiting a decision before final squash or any remote write
  When the owner approves the displayed version twice
  Then only one delivery proceeds and any rebase requires another decision
```

<!-- acceptance-case: AC-04 -->
### AC-04 — Collect feedback

```gherkin
Scenario: Collect feedback
  Given three Task Chat notes with annotated images saved through restart
  When the owner requests changes once
  Then one round preserves history, repeats verification and review, and returns a fresh preview and summary
```

<!-- acceptance-case: AC-05 -->
### AC-05 — Try a candidate

```gherkin
Scenario: Try a candidate
  Given two Tasks with distinct builds and multiple launch targets
  When the owner chooses Run this build
  Then only the selected local version starts and approval stays pending
```

## Constraints and risks

Freeze the inherited choice on first start. Preserve pending decisions across restarts. Check the candidate and target before delivery, invalidate approval on rework or rebase, and keep existing capability checks. Acknowledging artifacts never authorizes publication. Launch only on explicit user action and validate artifact ownership, paths and identity. Missing or stale builds must fail closed.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->
Development baseline b6941122 includes #139, #133, #129 and #128. The owner requested this draft and implementation on #152 in chat and confirmed reuse of the merged Task Chat controls.

<!-- section: delivery-brief -->
## Delivery brief

Keep policy and state transitions in Application, local artifact handling in Infrastructure, and commands and previews in Desktop. Show screenshots and copyable examples where available even when approval is off.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-02 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-03 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-04 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-05 purpose=acceptance shape=integration -->
| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Direct and PR delivery produce no final commit, target update or remote delivery writes while waiting and reject stale approval | Run `pwsh -NoProfile -NonInteractive -File ./build/verify.ps1` |
| AC-02 | Primary | only unstarted inheriting Tasks follow the change and both views identify the effective source | Check both defaults, overrides, reset and old running records without a setting (off) |
| AC-03 | Primary | only one delivery proceeds and any rebase requires another decision | Check direct and PR/MR paths, restart, changed target, push retry and no early draft, merge or Issue closure |
| AC-04 | Primary | one round preserves history, repeats verification and review, and returns a fresh preview and summary | Check dispatch count, retry after an interrupted Chat write, retained messages, ordered images and fresh decision after rework |
| AC-05 | Primary | only the selected local version starts and approval stays pending | With approval on and off, check missing and incompatible build instructions, enlarge and compare screenshots and run a copyable API sample distinguishing expected from observed output |
| AC-01 | Conditional | Only the selected candidate launches | Try two Task builds, then remove one and check the fallback. Inspect a UI screenshot and copy an API example. |

<!-- section: completion-criteria -->
## Completion

Verify inheritance, both overrides, restart, one feedback batch, new candidate, approval, automatic delivery and preview isolation. Update product documentation and review the final diff before marking ready.
