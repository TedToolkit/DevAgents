# Manage repository provider Connections at application scope

<!-- change-format: 3 -->
<!-- workflow-profile: controlled -->
<!-- change-kind: migration -->
<!-- change-status: in-progress -->
<!-- delivery-shape: single -->

- Priority: Unknown
- Source: [Issue #30](https://github.com/TedToolkit/DevAgents/issues/30).
- Governing records: [Product design](../../product/design.md), [engineering principles](../../principles/README.md), [project and task architecture](../../architecture/project-task-orchestration.md), [ADR-003](../../adr/ADR-003-application-repository-connections.md).
<!-- approval-source: maintainer 2026-12-21: confirmed Issue #30's application-owned Connections and explicitly requested its isolated worktree and implementation -->
<!-- candidate-binding: none -->

<!-- section: goal-rationale -->
## Goal and rationale

A maintainer configures a GitHub or GitLab Connection once in Application Settings and selects that Connection for any compatible registered Project across Workspaces. Today Workspace manifests own Connection definitions and the Workspace surface owns credential management. Repeated configuration prevents intentional reuse, and credential lifecycle is coupled to whichever Workspace is active.

<!-- section: scope -->
## Scope and non-goals

- Application-wide provider Connection catalog, verified accounts, display names, secure credential lifecycle and status; Project registration and rebinding; migration of existing Workspace registrations; production Desktop settings; authority-aware synchronization and recovery.
- Preserve native repository identities, checkout paths, target branches, intake configuration, host vault/session-only support, provider endpoint restrictions, project-local settings, existing legacy CLI behavior and independent checkout contents.
- The existing production Workspace lifecycle remains in scope. Shared catalog state and authority changes must also work for independent Workspace service instances. Introducing the future multi-window coordinator, OAuth, new repository creation or PR/MR delivery is outside this delivery.

<!-- section: behavior-contract -->
## Behavior contract

<!-- behavior-change: OB-01 -->
<!-- behavior-change: OB-02 -->
<!-- behavior-change: OB-03 -->
<!-- behavior-change: OB-04 -->
<!-- behavior-change: OB-05 -->
| ID | Observable boundary | Current | Expected | Preserved |
| --- | --- | --- | --- | --- |
| OB-01 | Connection management | Workspace UI and manifest define Connections | Application Settings manages reusable Connections even without an open Workspace | Verified native account and hidden token entry |
| OB-02 | Project authority | Workspace chooses a local Connection | Project selects a compatible catalog Connection; verify its exact native repository | Stable registration and explicit rebinding |
| OB-03 | Persistence | Version 1 manifest embeds Connection definitions | Version 2 manifest persists the selected Connection ID and expected native account ID; an installation-local versioned catalog owns definitions | Existing Workspace identity and project settings |
| OB-04 | Missing authority | Manifest requires every Connection to exist locally in that file | Present missing or incompatible reference as disconnected with explicit repair | No automatic substitution for bound projects |
| OB-05 | Rotation and removal | Active Workspace invalidates local observations | Shared credential generation and removal invalidate every affected Project | Independent Project binding and unrelated Connections |

<!-- acceptance-case: AC-01 -->
### AC-01 — Application-wide connection management

```gherkin
Scenario: Maintain a reusable Connection independently of Workspaces
  Given the application has no open Workspace
  When the maintainer creates a named GitHub or GitLab Connection using a verified account
  Then the catalog displays the provider, canonical endpoint, account, display name and credential status
  And the Connection survives restart without a persisted plaintext token
  And the maintainer can rename it, rotate its credential for the same account and remove it
```

<!-- acceptance-case: AC-02 -->
### AC-02 — Compatible project binding across Workspaces

```gherkin
Scenario: Reuse a Connection across Workspaces
  Given an application Connection grants access to two separately registered checkouts
  When the maintainer selects it for each Project
  Then both Project registrations reference the same catalog ID
  And each repository's access is verified before its binding is persisted
  And rebinding one Project affects only that Project
```

Only matching provider and canonical endpoint options are selectable. Keep independent IDs for multiple credentials for the same native account and endpoint. A discovered checkout with one usable compatible Connection may follow the existing automatic registration behavior. Multiple compatible choices require an explicit selection; a registered Project never switches Connection automatically.

<!-- acceptance-case: AC-03 -->
### AC-03 — Safe, repeatable migration

```gherkin
Scenario: Reopen a legacy Workspace
  Given a valid version 1 manifest with registered Projects and host-held credentials
  When the application migrates the Workspace
  Then existing Project identities, relative checkouts, settings and usable Connection IDs survive
  And Connection definitions are resolved through the application catalog
  And the version 2 manifest contains Project Connection IDs and expected account IDs without embedded Connection definitions
  And reopening or recovering after an interrupted migration cannot duplicate a Connection or Project
```

<!-- acceptance-case: AC-04 -->
### AC-04 — Recover a missing or incompatible binding

```gherkin
Scenario: Open a copied Workspace without its Connection
  Given a registered Project references an absent, removed or incompatible Connection
  When the Workspace opens
  Then the Project remains registered with an actionable disconnected state
  And no credential for a different account or endpoint is used automatically
  And selecting a compatible Connection with verified repository access restores synchronization
```

<!-- acceptance-case: AC-05 -->
### AC-05 — Credential lifecycle across Workspaces

```gherkin
Scenario: Rotate or remove a Connection during synchronization
  Given multiple registered Projects use the same Connection across Workspace service instances
  When its credential changes or the Connection is removed
  Then every linked Project invalidates observations from obsolete authority, including in-flight results and reopened caches
  And unrelated Projects retain their own authority and observations
  And removal leaves the affected registrations available for explicit rebinding
```

## Constraints and risks

- Keep provider-native credential SDKs in Infrastructure, business rules in Application and provider-neutral contracts in Application.Contracts; Desktop binds application commands and status.
- A Connection ID identifies one provider, canonical API endpoint and verified native account. Name/login are display metadata. A new account or endpoint requires a new Connection; preserve explicit per-Project selection. The portable binding includes a non-secret expected native account ID from the verified Connection, preventing a coincident or conflicting ID on another installation from authorizing a different account at the same endpoint. Credentials, including session-only fallback, remain in host storage or memory and outside JSON, logs and agent input.
- Version the catalog separately from the portable manifest. Persist catalog changes and manifest replacements atomically with serialized/revision-checked writes. Import trusted legacy definitions into the catalog before replacing their manifests. Repeated imports of an already matching ID are idempotent. Preserve the original ID and expected native account in the migrated Project even when that ID is absent, tombstoned or conflicts with the catalog. Such bindings remain disconnected until explicit repair, including conflicts on the same provider and endpoint with a different account. Never overwrite a conflicting catalog entry or resurrect a removed ID from an old manifest.
- Legacy credential migration may use only an independently trusted host-side association of credential, provider and canonical endpoint. The original GitHub-only vault namespace establishes the fixed public GitHub endpoint, subject to verified account identity. A generic GUID-keyed vault entry provides no endpoint provenance on its own. Where provenance is absent or ambiguous for either provider, require explicit credential entry or confirmation identifying the intended provider and endpoint, then verify the account. No provider call with an ambiguous stored credential is allowed. Lost or unavailable credentials produce a repairable disconnected state.
- A logical Connection ID is independent of the vault reference used for its current credential. Each replacement receives a new reference and generation. Persist the new secret first, then atomically publish its reference in the catalog. Before catalog publication the previous committed generation remains authoritative. After publication its previous reference is durably retired and cannot be reused, and the old secret may be cleaned up. Removal publishes a durable tombstone before vault cleanup. A failed or interrupted operation recovers the committed matching generation or a disconnected state; it cannot fall back across generations. Never publish a reference to an unverified secret. Unreachable vault entries can be retired without affecting Project bindings.
- The shared catalog owns connection availability and authority generation. Fence synchronization, cached observations and Task preparation by the binding and generation; ignore stale asynchronous results. Reopened Projects resolve against the current catalog; caches with missing or mismatched authority provenance cannot supply observations. A credential operation and the observation/admission decision must agree on the current committed generation.
- Preserve stricter provider endpoint validation and JSON validation supplied by the provider-neutral registration foundation. Escalate if a new credential provider, cross-installation secret synchronization or independent multi-window product delivery becomes necessary.

<!-- section: start-conditions -->
## Start conditions

<!-- change-prerequisite: none -->

The application catalog persistence and transaction boundary can be developed against repository baseline `6332184cced9474e1154954c751c5b932e97dd51`. Its schema depends only on stable repository platform, endpoint and native account identities. The complete candidate additionally depends on [Issue #28](https://github.com/TedToolkit/DevAgents/issues/28) supplying tested provider-neutral registration, endpoint normalization, native account/repository verification and GitLab synchronization. #28 has no tracked format-3 contract in this development baseline, so its readiness is checked against the actual integrated commit and verification evidence before touching its overlapping Workspace, credential and Desktop files. #28 remains an open integration prerequisite.

<!-- section: delivery-brief -->
## Delivery brief

- Deliver a shared application-owned Connection service and local persistence, legacy manifest migration, Project registration/rebinding and synchronization integration, plus Application Settings management and project-local selection in the production Desktop.
- Reuse the provider-neutral DTOs and provider ports supplied by #28, the existing host credential store and application-local persistence conventions. Keep the manifest's old schema reader isolated from ordinary new writes. Make unresolved bindings explicit without introducing synthetic native accounts.
- Likely touchpoints: Application.Contracts connection and Workspace services/DTOs, Application Connections and Workspace registration/synchronization, Infrastructure application settings/manifest/host vault/cache adapters, Desktop application settings and Project Settings/registration, localization and TUnit fixtures. Private types and edit sequence are implementation choices.
- Use controlled provider fixtures and isolated temporary settings roots. Actual account tokens are unnecessary for automated proof.

<!-- section: proof-plan -->
## Proof

<!-- primary-proof: AC-01 purpose=acceptance shape=component -->
<!-- primary-proof: AC-02 purpose=acceptance shape=component -->
<!-- primary-proof: AC-03 purpose=acceptance shape=integration -->
<!-- primary-proof: AC-04 purpose=acceptance shape=component -->
<!-- primary-proof: AC-05 purpose=acceptance shape=component -->
| Contract | Role | Observable assertion | Command or bounded procedure |
| --- | --- | --- | --- |
| AC-01 | Primary | Real catalog create/load/rename/reconnect/remove and status, persistent ID and no token in app JSON | TUnit Connections tests via `./build/verify.ps1` |
| AC-02 | Primary | Two Workspace registrations use one catalog entry, with access and provider/endpoint checks and isolated rebind | TUnit workspace registration/cross-workspace tests via `./build/verify.ps1` |
| AC-03 | Primary | Real v1-to-v2 migration, round trip, repeated import, interrupted-write recovery, malformed catalog, and collision cases preserve identity | TUnit manifest and catalog persistence tests via `./build/verify.ps1` |
| AC-04 | Primary | Missing/removed/incompatible ID including a same-endpoint account collision opens as disconnected; an ambiguous credential causes no provider call; explicit verified rebind restores access | TUnit Workspace opening and rebinding tests via `./build/verify.ps1` |
| AC-05 | Primary | Old results, caches and Task preparation authority cannot survive generation change, unrelated Projects unaffected, stale revisions and concurrent writers cannot overwrite removals, failure before and after each persistent mutation preserves coherent authority, session-only references cannot fall back after restart | TUnit concurrent synchronization and credential lifecycle tests via `./build/verify.ps1` |
| AC-01, AC-02, AC-04 | Conditional | Production Avalonia controls support catalog management and project selection/repair, including no open Workspace | Existing Avalonia Headless test harness |
| AC-03, AC-05 | Conditional | Endpoint provenance, no secret serialization, removal does not restore vault tokens, both providers' original registration/sync preserved | Controlled host vault/provider fixtures and full `./build/verify.ps1` |

<!-- section: completion-criteria -->
## Completion

All acceptance cases and conditional proof pass on the provider-neutral integrated candidate, including the repository's verification entry point and independent migration/security review. Update product design, architecture and README to establish application-owned catalog and portable Workspace references. Preserve the independent #28 GitLab registration outcome. Record candidate-bound proof and review before delivery; clean the temporary contract according to the repository workflow once its terminal state is recorded.
