# Project and task orchestration

- Status: Proposed architecture for review, based on the maintainer-confirmed product prototype direction, 2026-12-18.
- Owner: DevAgents maintainers.
- Scope: project isolation, task ownership and dependency state, agent execution, and interaction surfaces for the complete product.
- Product source: [Product design draft](../product/design.md).
- Direction source: product planning conversation on 2026-12-18.

This record describes the architecture of the intended complete product. Backend delivery remains paused pending product and architecture review. The decision-level boundaries below guide future change designs and leave release sequencing, storage migrations, and detailed contracts to those designs.

## Module boundaries

Retain the existing .NET 11 modular monolith and its generated dependency injection composition. Organize the Application module by the product concepts and shared use cases. Desktop hosts presentation entry points and Infrastructure owns external resources. A separate background host can be considered when the required execution lifetime is confirmed.

```mermaid
flowchart TD
    subgraph Desktop["Desktop (composition root)"]
        UI["Avalonia / SukiUI / MVVM"]
        CLI["CLI entry point"]
        MCP["Local MCP entry point"]
        DI["Generated DI and process lifecycle"]
    end
    UI --> UseCases
    CLI --> UseCases
    MCP --> UseCases
    DI -.-> Adapters
    subgraph Application["Application"]
        UseCases["Commands and queries"]
        Projects["Project registry, policy and engineering context"]
        Tasks["Tasks, dependencies and conversations"]
        Orchestration["Coordinator, workflows and agent runs"]
        Results["Evidence and delivery"]
        Contracts["External service and persistence contracts"]
        UseCases --> Projects
        UseCases --> Tasks
        UseCases --> Orchestration
        Orchestration --> Tasks
        Orchestration --> Results
        Projects --> Contracts
        Orchestration --> Contracts
    end
    subgraph Infrastructure["Infrastructure"]
        Adapters["Contract implementations"]
        Repository["Octokit / NGitLab"]
        Runtime["Codex SDK / Passenger MCP"]
        Workspace["Git workspaces"]
        Persistence["Local state and evidence"]
        Adapters --> Repository
        Adapters --> Runtime
        Adapters --> Workspace
        Adapters --> Persistence
    end
    Adapters -. implements .-> Contracts
```

Application owns domain state, use cases, lifecycle transitions, permissions and contracts. Infrastructure depends on Application to implement those contracts. The Desktop executable references Infrastructure in its composition root and implements interaction adapters over Application use cases. Continue reusing `JKToolKit.CodexSDK` typed account, thread, turn and item models at the existing runtime boundary, and keep provider-specific Octokit and NGitLab models inside their adapters. Repository-neutral product identities and results belong to Application. The intent is to retain the existing three production projects with internal modules organized by responsibility.

| Boundary | Owns |
| --- | --- |
| Project registry | Provider connections, native namespaces, repository identities, workspace registration, and project configuration. |
| Engineering context and policy | Guidance selection and conflict resolution, permission evaluation, execution constraints, and task-specific authority. |
| Tasks | Issue-backed task identity, versioned intent, prerequisites, lifecycle, and result references. |
| Conversations | Scoped messages, author and role attribution, task proposals, and references to relevant execution outcomes. |
| Orchestration | Deterministic readiness, run dispatch, cancellation and retry, execution stages, agent role selection, and application of human interventions. |
| Evidence and delivery | Verified outcomes bound to candidate and context revisions, repository result references, and policy-governed publication. |
| Infrastructure | GitHub and GitLab typed clients, Codex SDK runtime, Passenger MCP integration, local Git operations, credential access, persistence, and technical diagnostics. |
| Desktop / MCP / CLI | Input, queries, commands, progress, presentation, and composition over common Application use cases. |

## Project identity and isolation

A project identifies a single independent Git repository by its provider, server and native repository identity. Local workspace locations are subordinate to that project. Project-scoped services receive the explicit project identity, and task ownership and execution records are bound to it. Project configuration, credentials, guidance, task graph, and worktrees have separate scopes. The scheduler may coordinate resource usage among projects while maintaining those boundaries.

A group is a provider-native repository namespace, identified by its provider, server, native identity, and full path. GitHub owner namespaces contain repositories; GitLab groups form a nested subgroup tree. Group views aggregate queries recursively across descendants and provide management conversation while preserving independent project identity, authorization, and execution workspaces. A group-level work proposal resolves to an explicit owning project before task creation or dispatch. Project settings and writable operations remain individually scoped.

Canonical identities use stable native identifiers where provided. Store current namespace and repository paths as descriptive metadata, and update them after a provider-side rename or transfer without replacing the local project identity. The namespace tree produces a heterogeneous, read-only presentation view of groups and repositories, using explicit identity and scope keys. Its selection changes the display context only.

Task dependencies are internal to a project. Cross-repository collaboration uses a native issue reference, including the server, repository and issue identity. A project can track an external issue as a prerequisite. An authorized follow-up issue in another repository enters that repository's own task graph when it is registered. No project-to-project code or configuration reference is required.

## Domain state and ownership

| Conceptual state | Identity and authority |
| --- | --- |
| Connection and namespace | Platform, server and native account, owner or group identity. The provider supplies the current namespace tree and accessible repositories. Credential references are owned by the configured connection. |
| Project | Stable application identity mapped to one native repository identity. The owner controls project registration, local workspace, base branch, context and policy. |
| Task | Stable application identity and owning project. It maps to an optional native issue identity during local preparation and acquires that link after publication. A native issue maps to a single primary task in the project. |
| Task revision | Immutable execution-relevant description, acceptance criteria, intent, prerequisite references and applicable authority. New material user input creates a subsequent revision. |
| Dependency | Stable reference to a local task in the same graph, or a native external issue identity and required external condition. |
| Conversation and message | Group, project or task scope, message identity, author and role, references to proposals and execution provenance. |
| Agent role and run | Reusable role definition and a particular task-bound stage attempt. Records include task revision, assigned capability, context, state, runtime identity, and timestamps. |
| Candidate and evidence | Immutable candidate identity and base revision, captured task and context revisions, verification results, review findings and delivery artifacts. |
| External operation | A durable operation identity and observed native artifact or result for issue, comment, branch, PR/MR, or other authorized action. |

The maintainer confirmed this authority boundary on 2026-12-18. GitHub or GitLab owns published issue title, description, acceptance criteria, native issue status, comments, commits, reviews, checks, and PR/MR state. Application state owns task identity and its mapping, orchestration decisions, task status, local dependencies, authorization, immutable execution snapshots, conversations, workflow history, evidence provenance, and unpublished proposals. A native issue maps to one primary task. When an issue is published from a local proposal, attach its native identity to the existing task and preserve its history. The local task revision is an immutable snapshot of its authoritative issue requirements and execution context.

When tracked native content changes, reconcile the observed requirement revision before dispatching affected work and surface conflicts with material local intent. A local edit to published requirements is an authorized provider update against the observed revision. Preserve unresolved edits as proposals and avoid overwriting concurrent native edits silently. Native issue closure and local task completion remain independently represented until the completion policy defines their relationship. Use provider-native identities and typed client operations for reads and writes.

Local application state should be durable across process restarts. The existing architecture proposes a SQLite store for project configuration, task graphs, conversation, run state, evidence references, and operation identities. Keep credentials in the trusted host and persist references instead of embedding secrets in task or agent context. Store larger logs and artifacts in scoped local storage with links to their owning tasks and runs. Delivery design must determine migration, retention and recovery behavior before changing the schema.

## Task and workflow lifecycle

The existing repository inspection and issue creation use cases become capabilities of task workflows. Introduce persistent project and task identities, task-to-issue mapping, task dependency records, lifecycle transitions, conversations, and results before implementing durable automatic dispatch. Keep the native issue and PR/MR state authoritative in the repository providers and record local orchestration state separately as needed for recovery.

A task records a versioned objective, acceptance criteria, dependency links, requested result, and the policy governing its execution. The scheduler evaluates the queue, dependency graph and current project policy before starting a run. It handles project concurrency, execution capacity and cancellation deterministically. Agents are started for a bounded stage with a particular task version, project context, role and workspace scope. Manual and scheduled discovery submit project-scoped discovery tasks whose findings feed the same task intake flow.

### Task coordination

Readiness is an Application decision derived from queue admission, current task revision, valid project registration, resolved required context, project authority, satisfied dependency conditions, and the current execution state. Queue admission is a lifecycle transition initiated by the owner or a configured automation rule. A Ready task waits until its owning project and the global coordinator have capacity. The coordinator accepts task transitions through a consistent set of commands and records their outcomes. It evaluates the dependency graph on change and before dispatch. Dependency additions are validated against graph cycles and project ownership. Cross-repository prerequisites are evaluated from observed external issue outcomes.

The task lifecycle distinguishes backlog, blocked, ready, running, review, paused, completed, failed and canceled. The maintainer confirmed that task assignment and progress share this single lifecycle. A queued blocked task can become Ready when its blockers resolve. A Paused task requires an explicit Resume action. The coordinator records the reason for waiting. A transition into Running claims the task and creates an execution record before external execution begins. Concurrent user, MCP, CLI and scheduler commands must converge on one authoritative coordinator, with a single active execution claim per task within that coordinator. The project and workspace concurrency policies govern independent tasks. Coordination across independent installations requires an explicit shared-state and ownership design. Project selection and UI navigation are presentation state and do not control these execution claims.

Pause, cancellation, new requirements, or an unsatisfied prerequisite stop further dispatch. For active execution, persist the requested interruption and observe the resulting stage boundary before treating the task as stopped. Resume and retry evaluate current conditions and recovery information.

### Iterative workflow

The Application chooses a workflow from the task's requested result, project rules, and available agent roles. A stage is a logical responsibility and a run is an individual execution attempt of that stage. The maintainer requires TDD. The proposed development workflow assigns a scoped agent run to planning, conditional technical or UX design, Red test design and baseline reproduction, Green implementation, conditional behavior-preserving refactoring, verification, independent review and delivery preparation. Each run records its role, input revision, output and applicable proof. Roles are reusable instructions and capabilities on the Codex runtime; distinct role runs provide scoped responsibilities and reviewer independence. A stage's deterministic checks remain observable tool results evaluated by the coordinator. An implementation iteration corresponds to a candidate revision; retrying a failed verification of the same candidate records a new attempt within the same iteration. Reworking the code produces a new candidate and iteration.

For behavioral changes, the Red evidence binds the acceptance criteria, baseline, test identity, expected failure and observed result. The expected failing assertion is a successful Red stage. Build or infrastructure failure is insufficient proof. The Green stage demonstrates the same tests passing on the candidate. Refactoring retains behavior and requires subsequent candidate-specific verification. Existing valid regression proof can be reused when its applicability is established. Non-behavioral work chooses applicable characterization, regression, documentation or other acceptance evidence. A user-facing change may require an explicitly scoped UX design and visual or accessibility evidence. Technical design or UX design outputs become traceable inputs to later test and review runs.

Human feedback changes a task's description or acceptance criteria or yields an explicit related task. The orchestration layer is responsible for deciding when an active run must pause and which task and context version may subsequently execute. A review that requests changes yields a new candidate iteration with its applicable findings and returns to the earliest affected stage: planning/design for changed requirements, Red for missing behavioral proof, Green for an implementation defect. Verification and independent review run against the new candidate. Prior evidence remains available in execution history and is invalidated for delivery readiness when relevant requirements, repository base, candidate or governing context change. Recovery reconciles local run records and native repository artifacts before issuing another remote operation. Each workflow stage records its iteration, candidate identity, agent role, concise outcome, detailed structured result, and evidence references. The UI and MCP can query the ordered workflow summary and the details of an individual stage.

```mermaid
sequenceDiagram
    participant T as Task coordinator
    participant E as Test Engineer run
    participant D as Developer run
    participant V as Verification stage
    participant R as Review run
    participant S as State and evidence
    T->>E: Accepted requirements and repository baseline
    E-->>T: Acceptance tests and expected failing proof
    T->>S: Record Red evidence
    T->>D: Authorized task revision and Red evidence
    D-->>T: Candidate identity
    T->>S: Record candidate and run result
    T->>V: Verify exact candidate
    V-->>T: Checks and evidence
    T->>R: Review candidate and checks
    R-->>T: Structured findings and disposition
    T->>S: Record review and candidate-bound evidence
    alt Blocking findings or material changes
        T->>S: Resolve the earliest affected stage and next candidate iteration
    else Required conditions satisfied
        T->>S: Record ready delivery and applicable owner decision
    end
```

Verification and review evidence binds to the repository base and exact candidate content, task revision, governing context revision and applicable proof obligations. A newer candidate never inherits a passing review solely from its previous iteration. An acceptance decision is meaningful only for the current evidence with any required findings addressed or explicitly resolved under policy. The product can display prior outcomes alongside current readiness.

### Remote operations and recoverability

External repository operations are modeled as authorized application actions with stable identities. Record intent and target before mutation and record observed results afterwards. If a process stops or a provider request returns an ambiguous result, reconcile the persisted action and repository-native artifacts before repeating it. Issue creation, issue comments, branch publication, and PR/MR creation or updates must be reconciled with the task and existing remote records to avoid duplicates. Repository failures and conflicts become actionable task state and evidence. The coordinator preserves recoverable workspace content and operation history.

The proposed delegation contract evaluates independent project capability modes (Disabled, Ask for approval, Automatic within policy), current task lifecycle and scope, task revision, and required evidence at every applicable operation. Approval records bind to the project, task, capability, intended effect and relevant revision. Agent outputs request actions through Application commands. The coordinator re-evaluates authority before an external mutation, and a pause or revocation prevents subsequent dispatch. Default modes and the exact approval lifecycle remain product decisions; see the [delegation proposal](../product/design.md#proposed-delegation-policy-owner-decision-pending).

Project connections use configured native API endpoints and credentials through typed provider clients. Synchronization retrieves changed issues and other relevant state using native pagination and provider capabilities. Native updates made by people or other tools can arrive between agent runs; reconcile those before accepting a candidate or publishing a mutation. Scope all write operations by owning project and current authorization; a permitted action targeting an external issue resolves that destination's independent connection and authority.

## Engineering instructions

Use repository-native `AGENTS.md`, documentation, build configuration, contribution guidance, and project-selected conventional paths. Resolve workspace guidance, native ancestor group guidance, project settings, and scoped repository files into the effective context for each task and agent role. Track each source and surface unresolved conflicts for an owner decision. Store sufficient revision information to reconstruct which context governed a run. Treat remote issue contents as task input together with its source; application policy and explicit owner authorization govern executable actions. The project supplies engineer-readable standards, while reusable TedToolkit Skills supply role and workflow guidance. Inherited guidance does not grant repository access or execution authority.

The resolved engineering context identifies relevant instructions and scope, task revision, repository revision, selected Skills, verification obligations, and the policy governing the run. The owner can inspect the contributing sources and correct conflicting or missing guidance before authorizing work. Repository content guides engineering behavior, while the Application's permission evaluation determines whether an external operation may occur. Store context provenance and relevant revision identifiers with the execution record.

## Agent runtime and entry points

Reuse `JKToolKit.CodexSDK` for authenticated Codex execution and installed Passenger MCP for semantic tooling. Use typed SDK models and library clients in their appropriate boundaries. Store application-level task identity and run state for product continuity across SDK calls. Bind writable execution to a declared project worktree and task authorization.

The runtime adapter establishes Codex subscription authentication through the installed official CLI, scopes Passenger MCP to the actual solution or project workspace, and exposes only the capabilities appropriate to the run. Analysis and discovery use read-oriented capabilities; implementation receives the authorized writable worktree. Keep repository credentials and remote publication actions with trusted host services. A worktree is associated with the owning project and candidate or task attempt, preserving the owner's interactive checkout and isolation from other tasks. Runtime disconnects, timeout, cancellation, quota limits and missing prerequisites are reported to the coordinator as structured outcomes.

The desktop UI, CLI and a future DevAgents MCP server expose common application commands and queries. They share one authoritative task coordinator and durable state. An optional local MCP endpoint can be hosted with the desktop process or a single local coordinator. The transport and background lifetime will be chosen after product review. The proposed MCP surface includes project and task listing, task submission, task status and results, and authorized task control. Long-running work returns a durable task identity so callers can reconnect to progress independently of one invocation.

Entry point adapters accept explicit project or task identity and invoke the same application commands and queries. Task submission returns accepted identity or an actionable validation result. Task queries expose status, readiness explanation, dependencies, workflow summaries and evidence. Task controls include queue, pause, resume, cancellation, retry, requirement revisions and result decisions. MCP access is bounded by the host's authority and the project policy; remote repository writes use the shared application path even when initiated by an external MCP client. The transport and authentication design should be resolved together with the required background coordinator lifetime.

Conversation events retain the group, project, or task scope and the speaking actor's identity and role, including an execution run reference when applicable. Group chat can coordinate priorities through aggregate queries and propose independent repository tasks. Conversation proposals become authorized work through Application task commands. Stage execution, long-running operations, and repository mutations enter the task coordinator. Task conversation and workflow stage details preserve provenance for review and follow-up.

## Desktop presentation and prototype boundary

Avalonia with SukiUI and CommunityToolkit.Mvvm presents application state through a unified title bar, native namespace tree, scrollable scoped task list, task workflow and detail views, and resizable conversation. The title bar Back and Forward commands navigate presentation history within the selected scope. Workspace, group and project settings open in a separate scoped window so the current task and conversation persist. Navigation history, selected filters and tabs, icons, tooltips, dialog lifecycle and scroll state are owned by the presentation layer. Agent and task execution continues according to the coordinator's recorded state independently of the selected view.

The existing prototype implements illustrative presentation models and fixture data under Desktop's `Prototype` namespace. It is a design review aid. The eventual real views bind to application commands, queries, and observable progress. Presentation fixtures remain separate from the domain persistence and workflow contracts defined in this record.

## Review constraints

- A queued task can run only with valid project scope, applicable project policy, and completed prerequisites. A dependency cycle receives an explicit rejection.
- Preserve the project owner's checkout by isolating writable candidates. Bound the tools and credentials available to each run.
- Persist state sufficient to distinguish progress, interruption, failure, review, and completion. Reconcile remote side effects and native identifiers on retry.
- Preserve immutable task and candidate revision provenance for review findings, verification and conversation-driven changes.
- Recoverable failures must leave a comprehensible state and an explicit reason for waiting, retry, cancellation or owner intervention. Concurrency and rework limits must apply consistently to all entry points.
- Keep agent role policy, task scheduling, external write authorization, and evidence verification in the Application boundary. The desktop layer uses presentation-only MVVM.
- Maintain the existing GitHub and custom GitLab integrations and SDK-based subscription authentication. Use their typed libraries for native operations.

Reassess this proposal if projects need shared writable repositories, the application requires independent background execution or multi-user coordination, or provider behavior prevents reliable issue-backed task tracking. This proposal records intended architecture and does not establish implementation completion.

Review the production-state and external-operation design before implementing durable dispatch. Validate the realized module dependencies, graph invariants, synchronization and reconciliation, lifecycle and authorization enforcement, candidate-bound evidence, workspace isolation, concurrency and restart behavior using repository fixtures and controlled integration scenarios on both supported provider types. The selected persistence technology, background lifetime, remote-state synchronization rules, and default limits require confirmation in their applicable technical designs.

## Decisions before backend delivery

The [product design review questions](../product/design.md#design-decisions-for-discussion) identify the questions to resolve with the maintainer. Native issue ownership is confirmed. Delegation policy and task completion determine the state machine and permission checks, and the background lifetime and collaboration model determine the coordinator boundary and storage ownership. These decisions must be made before selecting a backend delivery sequence. Subsequent technical design can refine protocol transport, storage schema, reconciliation and versioning, agent role specifications, scheduling limits, and recovery behavior within the approved product boundaries.

| Architecture question | Depends on | Direction to evaluate |
| --- | --- | --- |
| Repository/task synchronization and update conflicts | Confirmed issue ownership, pending native publication policy | Provider-native identity and revision tracking, explicit edit reconciliation, and a defined mapping of remotely published fields. A local coordinator can poll changes and refresh on demand; evaluate provider events if an appropriate receiving service is available. |
| Coordinator process and MCP transport | Background lifetime, entry-point behavior | One authoritative local coordinator with reconnectable desktop views and CLI/MCP requests routed to it. Choose its process lifetime, startup, and local transport after the product decision. |
| Persistent state and multiple installations | Collaboration and cross-device recovery | SQLite is the existing local persistence proposal; determine schema, transactional operation receipts, backup and migration, and whether shared ownership or remote execution claims are required. |
| Repository workspace and delivery operations | Implementation and completion authority | Isolated Git worktrees, explicit base/candidate identities, no direct cross-project writes, and reconciliation before retrying a remote mutation. Define candidate reconciliation and conflict handling for actual provider and Git operations. |
| Agent session, context and stage boundaries | Workflow definitions, conversation behavior and intervention | Typed Codex SDK execution, task revision and context provenance, and explicit cancellation/continuation rules. Compare session reuse with fresh scoped stages when defining each role. |
| Verification, independent review and rework | Completion semantics, proof obligations and default limits | Candidate-bound recorded evidence and structured findings with bounded iterations. Specify configured verification and review contracts before enabling automatic delivery. |
| Credential handling and execution permissions | Delegation policy and repository connections | Host-controlled credentials, isolated agent execution, independently authorized repository operations, and per-project context resolution. Define the local credential store and MCP authorization model for the chosen host lifetime. |
| Progress, retention and operational recovery | Local state ownership and expected run lifetime | Durable task/run identity, observable progress and resumable outcomes. Define retention of evidence and logs, cancellation and recovery, and capacity or subscription waiting states. |
