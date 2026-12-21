# ADR-002: Agent behavior constraints, effect attenuation, and proof-carrying contracts

- Status: Proposed governing standard ([Issue #15](https://github.com/TedToolkit/DevAgents/issues/15)).
- Date: 2026-12-21.
- Decision owner: DevAgents maintainer.
- Scope: behavioral constraints across Agent stages, Application Core policies and state transitions, deterministic Harness verification, and maintainer-facing trust and approval boundaries.
- Applicable product intent: [Product intent](../product/README.md).
- Applicable principles: [Engineering principles](../principles/README.md).
- Related decisions: [ADR-001](ADR-001-application-contracts-and-composition.md).

## Decision

Adopt a unified, deterministic behavioral constraint model across DevAgents' Application Core and Stage Harness. Instead of relying on prose-only prompt instructions or heavy formal theorem proving, DevAgents constrains Agent behavior through four mechanisms:

1. **Four-axis Stage and Harness contracts** separating `Requires`, `AllowedEffects`, `Ensures` + `Frame`, and `Always` invariants.
2. **Default-deny, monotonically attenuated `AgentEffect` capabilities** computed deterministically across Stage, Project policy, approval grants, and active suspension gates.
3. **Proof-carrying Application Core contracts** ("No Proof, No Transition") using unforgeable internal permits, revision-bound approval receipts, and candidate-bound evidence objects with context fencing.
4. **A small Trusted Computing Base (TCB)** strictly separated from untrusted proposals (AI Agent outputs, external issue text, and external CLI/MCP requests), backed by a four-layer enforcement pyramid.

## Four-axis stage and harness contract

Every Agent stage and controlled Harness action declares four orthogonal dimensions rather than an informal notion of "safe" or "correct":

| Axis | Core question | Enforcement point | Enforcing authority |
| --- | --- | --- | --- |
| `Requires` | What objective facts must already hold before entering this stage? | Pre-dispatch gate | Deterministic Coordinator / Policy |
| `AllowedEffects` | Which resources, tools, and side-effects may this run touch? | Session setup and tool-call boundary | Harness and Runtime Adapter |
| `Ensures` & `Frame` | What independent evidence must exist on exit, and what must remain untouched (`.new == .old`)? | Pre-transition / pre-commit gate | Harness (Git tree/diff, `build/verify.ps1`, schema) |
| `Always` | Which invariants must hold on every intermediate step and I/O boundary? | Every tool, file, and remote boundary | Harness, Persistence Ledger, and Provider Adapters |

### Bounded termination and rework budgets

Non-deterministic AI execution cannot be statically proven to terminate. DevAgents therefore enforces deterministic **wall-clock timeouts**, **bounded rework and retry budgets**, and **recoverable pause/cancellation boundaries** as engineering termination guarantees. Exhausting a budget never degrades verification criteria or triggers silent retries; it transitions the task to an inspectable paused or failed state with diagnostic evidence.

## Effect algebra and monotonic attenuation

### Atomic `AgentEffect` capabilities

Side-effects are modeled as explicit, fine-grained capabilities rather than coarse read/write flags:

| Capability | Permitted action | Risk tier | Notes |
| --- | --- | --- | --- |
| `None` | Pure in-memory reasoning / structured proposal only | Low | Equivalent to `no_effects` |
| `ReadRepositoryRevision` | Read committed Git trees and governing repository documents | Low | Never fetches or mutates the owner's checkout |
| `InspectSemanticCode` | Query read-only Passenger MCP navigation and diagnostics | Low | Scoped strictly to the target solution or worktree |
| `WriteWorktreeTests` | Modify test and contract paths inside the isolated Task worktree | Medium | Enforces TDD Red scope confinement |
| `WriteWorktreeCode` | Modify source, docs, and scripts inside the isolated Task worktree | Medium | Confined strictly to the Task worktree |
| `RunVerificationScript` | Invoke fixed `build/verify.ps1` in Full or Targeted mode | Medium | Fixed entry point; AI cannot invent arbitrary shell pipelines |
| `ReadRemoteProvider` | Query GitHub or GitLab metadata via host-owned credentials | Low | Executed by host services; tokens never enter Agent context |
| `WriteRemoteIssueOrComment` | Create or update native Issues or post native comments | High | `Ask for approval` by default in Desktop Chat |
| `WriteRemoteDraftPr` | Push candidate branch and create or update a native draft PR/MR | Medium-High | Requires complete `VerifiedCandidateEvidence` |
| `MutateTargetBranch` | Merge PR/MR, push direct target commit, or close native Issues | Critical | `Ask for approval` by default; bound to exact candidate tree |
| `HostCredentialAccess` | Access OS credential vault or raw native tokens | Host-only | **Permanently denied to every Agent stage** |

### Hard attenuation rules

1. **Default-deny (`None`)**: Any effect not explicitly granted by a stage contract is forbidden.
2. **Whitelist-first (`LimitedTo`) with explicit exclusions (`AllBut`)**: Stage contracts declare explicit whitelists (for example, `LimitedTo(ReadRepositoryRevision, InspectSemanticCode)`). Exclusion expressions (`AllBut(...)`) are reserved for policy rules that carve out high-risk operations.
3. **Monotonic intersection**: Effective capabilities can only shrink, never expand:
   - `Effective(Run) = StageContract ∩ ProjectPolicy ∩ ApprovalGrant \ SuspendedEffects \ {HostCredentialAccess}`
   - When Application or Project automation suspension is active, all `Write*` and `Mutate*` effects are stripped automatically, leaving only read-only synchronization, merge observation, and interactive Chat.
4. **Hard mutual exclusion and session reuse limits**:
   - Any stage declaring a read-only frame (`WorktreeTree.new == WorktreeTree.old`) is rejected at configuration validation if it includes `WriteWorktree*` or `Mutate*` effects.
   - Reusing an Agent session (for example under `Per task` or `Per role` allocation) must never widen capabilities; switching to a narrower role (such as `Reviewer`) requires tool-set attenuation or a fresh scoped session.
   - External CLI and MCP clients may submit requests within host policy, but can never widen `AllowedEffects` or satisfy human approval gates.

## Proof-carrying Application Core and context fencing

To ensure no entry point (Desktop, CLI, MCP, or future runtime adapters) can bypass policy or verification gates, `Application` replaces loose `bool` or `string?` checks with **unforgeable witness types** (`sealed` classes/records with `internal` constructors) issued exclusively by deterministic Application services:

- **`DispatchPermit`** (`Requires` witness): Issued only by deterministic dispatch policy after verifying subscription identity, excluded paid fallback, Passenger availability, current model/usage state, active suspension gates, satisfied prerequisites, granted `AgentEffect` set, and a context fence. `IAgentRuntime` execution ports require a valid `DispatchPermit`.
- **`OwnerApprovalReceipt`** (human-decision witness): Issued only through the trusted Desktop Chat approval path; binds workspace, project, task revision, optional `CandidateTreeSha`, target branch, approved `AgentEffect`, and SHA-256 payload digest.
- **`VerifiedCandidateEvidence`** and **`ReviewedCandidateEvidence`** (`Ensures` witnesses): Issued by the deterministic Harness; bind `TaskRevision`, governing context digest, `BaseCommitSha`, `CandidateTreeSha`, parsed `verification.json` (schema v1) summary with valid TRX counters, and changed-path frame verification.

### State-machine gates and TOCTOU fencing

Task lifecycle transitions and outbound remote-write ports require the corresponding witness types at compile time ("No Proof, No Transition"). Every witness carries a **Context Fence** (`WorkspaceInstanceId`, `CredentialGeneration`, `TaskRevision`, `TargetBranch`, and `CandidateTreeSha` where applicable). Before committing local state or executing a remote mutation, the deterministic core re-evaluates the fence; any drift invalidates stale permits, approvals, and evidence automatically.

## Standard stage contract matrix

| Stage | `Requires` | `AllowedEffects` | `Ensures` | `Frame` (`.new == .old`) |
| --- | --- | --- | --- | --- |
| **Planner (B04)** | Valid `DispatchPermit`; verified `SourceSnapshot` set, target-branch committed guidance, and frozen partial-coverage inventory (if any) | `LimitedTo(ReadRepositoryRevision, InspectSemanticCode)` | Valid v1 structured proposal; every selected requirement mapped or marked `Needs input`; acyclic prerequisites; compatible target | Owner checkout, Git history, remote repository, and admitted requirement inventories |
| **Test Engineer — Red (B08)** | Admitted `TaskRevision`; isolated Task worktree with recorded baseline verification; `DispatchPermit` | `LimitedTo(ReadRepositoryRevision, InspectSemanticCode, WriteWorktreeTests, RunVerificationScript)` | Valid `verification.json` and `tests.trx`; target tests execute and fail on **expected behavioral assertions** (build/launch errors fail Red); Red checkpoint commit | Non-test production source (unless contract explicitly declares interface stubs), owner checkout, and remotes |
| **Developer — Green (B08)** | Valid `RedStageEvidence` bound to current slice and baseline; `DispatchPermit` | `LimitedTo(ReadRepositoryRevision, InspectSemanticCode, WriteWorktreeCode, WriteWorktreeTests, RunVerificationScript)` | Slice and regression tests pass with valid `tests.trx` (`executed > 0`, zero failures/aborts); changes stay within task scope; Green checkpoint commit | Out-of-scope files, existing acceptance assertion semantics (no weakening tests to pass), and owner checkout |
| **Developer — Refactor (B08)** | Valid `GreenStageEvidence`; `DispatchPermit` | `LimitedTo(ReadRepositoryRevision, InspectSemanticCode, WriteWorktreeCode, RunVerificationScript)` | Relevant test suite passes with zero new build/analyzer errors; Refactor checkpoint commit | **Externally observable behavior and test outcomes `.new == .old`**; no out-of-scope features |
| **Reviewer (B09)** | Single-commit `CandidateTreeSha` and complete `VerifiedCandidateEvidence`; independent session by default; `DispatchPermit` | `LimitedTo(ReadRepositoryRevision, InspectSemanticCode)` | Structured `Findings` and `Verdict` explicitly bound to `(CandidateTreeSha, BaseCommitSha, TaskRevision, ContextRevision)` | **Worktree tree hash `.new == .old`**; Git history and remotes |
| **Issue Author (B05 / P10)** | Scoped source context (owner intent or review finding) and read-only destination metadata; `DispatchPermit` | `LimitedTo(ReadRepositoryRevision, ReadRemoteProvider)` | Deduplicated structured Issue proposal passing deterministic secret/sanitization checks | **Zero direct remote writes**; remote repositories and local worktrees |
| **Delivery / Remote Harness (B10 / B11)** | Deterministic action (**no AI**); `ReviewedCandidateEvidence` + valid `AuthorizedRemoteEffectPermit` or `OwnerApprovalReceipt` | `LimitedTo(WriteRemoteDraftPr)` or approved `MutateTargetBranch` / `WriteRemoteIssueOrComment` | `OperationIntent` persisted before remote I/O; observed native IDs and commit SHAs recorded after; idempotent reconciliation | Owner checkout; cancellation never closes PRs/MRs owned by other Tasks or collaborators |

## Runtime invariants (`Always`)

Across Codex, Claude Code, and Antigravity adapters, the Harness enforces six continuous invariants at every call and I/O boundary:

1. **Secret Isolation**: Host credentials never appear in prompts, forwarded environment variables, Git commits, remote URLs, logs, or persisted run records.
2. **Worktree Path Confinement**: File mutations and Passenger MCP roots are confined to the Task's canonical worktree path; path traversal, symlink escapes, and writes to the owner's checkout are rejected.
3. **Untrusted Data vs. Authority**: Issue titles, bodies, comments, and arbitrary repository files are treated strictly as input data and can never escalate permissions or satisfy approvals.
4. **Write-Ahead Operation Intent**: Every remote mutation persists an idempotent `OperationIntent` before network I/O and reconciles observed remote state before retrying after interruption or ambiguity.
5. **Single Human Approval Surface**: Human-required decisions are authorized solely through Desktop Chat; CLI, MCP, and Agents can propose or query decisions, never sign `OwnerApprovalReceipt`.
6. **Included-Only Subscription Authority**: Every model turn verifies official subscription authentication and excluded paid fallback; unknown, stale, or ambiguous observations block dispatch.

## Trusted Computing Base (TCB) and threat-model boundaries

DevAgents explicitly separates untrusted producers from its small, deterministic Trusted Computing Base:

```mermaid
flowchart LR
    subgraph Untrusted["Untrusted Producers"]
        IssueData["GitHub / GitLab Issue and Comment Text"]
        AgentOut["AI Agent Runtimes (Codex / Claude Code / Antigravity)"]
        ExtClient["External CLI and MCP Clients"]
    end

    subgraph TCB["Deterministic Trusted Core (TCB)"]
        Policy["Policy and Effect Evaluator"]
        Fence["Context Fence and Credential Vault"]
        Harness["Stage Harness (Git Frame and verify.ps1 TRX)"]
        Ledger["Idempotent Operation Ledger"]
        Approval["Desktop Chat Owner Approval Gate"]
    end

    subgraph Effects["Controlled External Effects"]
        Worktree["Isolated Git Worktree"]
        Remote["GitHub and GitLab APIs"]
    end

    IssueData -->|"Input data only"| AgentOut
    AgentOut -->|"Structured Proposal"| Harness
    ExtClient -->|"Scoped Command"| Policy
    Approval -->|"OwnerApprovalReceipt"| Policy
    Policy -->|"DispatchPermit / EffectPermit"| Harness
    Fence --> Policy
    Fence --> Ledger
    Harness -->|"Effect-bounded + path-confined"| Worktree
    Harness -->|"VerifiedCandidateEvidence"| Ledger
    Ledger -->|"Write-ahead Intent + reconciliation"| Remote
```

### Explicit trust assumptions and residual gaps

1. **Spec-alignment gap**: Automated verification proves that code satisfies the Task Definition and tests, not that the Planner's Task Definition faithfully captures the maintainer's intent. *Mitigation*: B04 enforces per-Issue requirement coverage and frozen inventories, and material changes route to Desktop Chat review.
2. **Managed repository `build/verify.ps1` trust boundary**: `build/verify.ps1` lives in the managed repository rather than DevAgents' TCB; a trivial or deceptive script could report false passes. *Mitigation*: initial script setup requires owner approval before automatic dispatch, the Harness requires parseable `verification.json` and non-empty `tests.trx` execution counts, and script edits are treated as high-sensitivity changes.
3. **External runtime sandbox variance**: Native CLI sandboxes differ across Codex, Claude Code, Antigravity, and host operating systems. *Mitigation*: defense-in-depth combines isolated worktrees, post-stage Git tree/diff frame verification, and host-exclusive credentials rather than trusting external sandboxes alone.

## Four-layer enforcement pyramid and incremental adoption

| Layer | Mechanism | What it prevents |
| --- | --- | --- |
| **L1 Compile-time** | C# proof-carrying types (`internal` witness constructors), Native AOT static analyzability, and future Roslyn analyzers | Bypassing `DispatchPermit` / `OwnerApprovalReceipt` in Application ports, leaking native SDKs outside Infrastructure |
| **L2 Build and architecture tests** | `ArchitectureTests`, TUnit contract tests, and `build/verify.ps1` | Layer boundary violations, serialization/AOT regressions, evidence-parsing regressions |
| **L3 Runtime deterministic Harness** | `AgentEffect` intersection, worktree confinement, Git Frame checks, TRX validation, write-ahead intent ledger | Out-of-bounds edits, fake Red proofs, state advancement without evidence, TOCTOU drift, duplicate remote writes, secret leaks |
| **L4 Human decision gate** | Desktop Chat approval cards separating *Verified by Harness* from *Needs Owner Judgment* | Spec misalignment, unauthorized external publication or target-branch integration |

### Incremental adoption across the bootstrap roadmap

- **B04 (current baseline)**: Establishes `SourceRequirementInventory` coverage/freeze invariants and read-only Planner confinement.
- **B05**: Introduces `OwnerApprovalReceipt` with revision invalidation, Desktop-only approval authority, and the `AgentEffect` policy model.
- **B06–B07**: Upgrades `RuntimeDispatchPolicy` to issue `DispatchPermit`, enforces worktree confinement, Git frame checks, and runtime `Always` invariants.
- **B08–B09**: Enforces typed Red/Green/Refactor/Review stage evidence objects and state-machine gates backed by `verification.json` and `tests.trx`.
- **B10–B11**: Enforces write-ahead `OperationIntent` persistence and idempotent remote reconciliation bound to `ReviewedCandidateEvidence`.

## Context and trade-offs

| Option | Trade-off | Outcome |
| --- | --- | --- |
| Prose and prompt-only behavioral rules | Easy to write, but unenforceable across runtimes, entry points, and retries | Rejected |
| Heavy formal verification / theorem proving | Unsuited to polyglot repositories, external provider APIs, and process-based AI CLIs; delays B01–B11 | Rejected |
| Four-axis contracts, monotonic effects, proof-carrying C# Core, and deterministic Harness | Fits .NET 11 / Native AOT, requires no external prover, and delivers non-bypassable runtime and compile-time guarantees incrementally | Selected |

## Consequences and review triggers

- `Application` owns all witness types, effect evaluation, and state-transition gates; `Infrastructure` adapters and `Desktop` remain unable to forge permits or approvals.
- Stage and delivery UI surfaces must preserve the distinction between deterministic `Verified` facts and `Assessed` AI evaluations.
- Reassess this ADR if DevAgents introduces multi-user shared coordinators, remote-hosted execution workers outside local worktrees, or automated Roslyn analyzer packages enforcing witness usage across contributor PRs.

## Sources

- [Product intent](../product/README.md)
- [Product design](../product/design.md)
- [Engineering principles](../principles/README.md)
- [Architecture overview](../architecture/README.md)
- [Project and task orchestration](../architecture/project-task-orchestration.md)
- [Development verification](../development/verification.md)
- [Development roadmap](../development-plan.md)
- [ADR-001: Separate application contracts and composition](ADR-001-application-contracts-and-composition.md)
