# Project and task orchestration

- Status: Proposed architecture for review, based on the maintainer-confirmed product prototype direction, 2026-12-18.
- Owner: DevAgents maintainers.
- Scope: project isolation, task ownership and dependency state, agent execution, and interaction surfaces for the complete product.
- Product source: [Product design draft](../product/design.md).
- Direction source: product planning conversation on 2026-12-18.

This record describes the architecture of the intended complete product. Backend delivery remains paused pending product and architecture review. The decision-level boundaries below guide future change designs and leave release sequencing, storage migrations, and detailed contracts to those designs.

The governing [engineering principles](../principles/README.md) require deterministic software first, harness-governed AI, repository-owned engineering files, isolated task candidates and TDD.

## Module boundaries

Retain the existing .NET 11 modular monolith and its generated dependency injection composition. The complete product targets Windows, macOS and Linux through the cross-platform Desktop, Application and Infrastructure boundaries. Keep operating-system-specific process, credential, file, tray and other integrations behind appropriate host adapters and expose unavailable features according to observed platform and runtime capabilities. Organize the Application module by the product concepts and shared use cases. Desktop owns the process lifetime and composition root; Infrastructure owns external resources. A single coordinator runs in the Desktop process and continues while its windows are closed through a system tray presence. Explicit Exit initiates a recoverable shutdown and prevents new dispatch. A subsequent launch reconciles durable claims and outstanding repository operations before resuming eligible work.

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
        Runtime["Subscription runtime adapters / Passenger MCP"]
        Workspace["Git workspaces"]
        Persistence["Local state and evidence"]
        Adapters --> Repository
        Adapters --> Runtime
        Adapters --> Workspace
        Adapters --> Persistence
    end
    Adapters -. implements .-> Contracts
```

Application owns domain state, use cases, lifecycle transitions, permissions and contracts. Infrastructure depends on Application to implement those contracts. The Desktop executable references Infrastructure in its composition root and implements interaction adapters over Application use cases. The existing Codex-specific Application boundary will evolve into a runtime-neutral contract for session identity, execution requests, normalized events, usage observations, capabilities and outcomes. Reuse `JKToolKit.CodexSDK` typed account, thread, turn and item models inside the Codex adapter. Keep other runtime-native protocol types and Octokit and NGitLab types inside their respective adapters. The intent is to retain the existing three production projects with internal modules organized by responsibility.

| Boundary | Owns |
| --- | --- |
| Project registry | Provider connections, native namespaces, repository identities, workspace registration, and project configuration. |
| Engineering context and policy | Guidance selection and conflict resolution, permission evaluation, execution constraints, and task-specific authority. |
| Tasks | Issue-backed task identity, versioned intent, prerequisites, lifecycle, and result references. |
| Conversations | Scoped messages, author and role attribution, task proposals, and references to relevant execution outcomes. |
| Orchestration | Deterministic readiness, run dispatch, cancellation and retry, execution stages, agent role selection, and application of human interventions. |
| Evidence and delivery | Verified outcomes bound to candidate and context revisions, repository result references, and policy-governed publication. |
| Infrastructure | GitHub and GitLab typed clients, subscription runtime adapters, Passenger MCP integration, local Git operations, credential access, persistence, and technical diagnostics. |
| Desktop / MCP / CLI | Input, queries, commands, progress, presentation, and composition over common Application use cases. |

## Project identity and isolation

A project identifies a single independent Git repository by its provider, server and native repository identity. A project may register an existing native repository or create and initialize a new one under an explicitly selected connected provider namespace. The registry coordinates the authorized provider creation, stable identity, local checkout and guided Setup. Repository creation and initial setup are recoverable project-scoped operations. Local workspace locations are subordinate to that project. Project-scoped services receive the explicit project identity, and task ownership and execution records are bound to it. Project configuration, credentials, guidance, task graph, and worktrees have separate scopes. The scheduler may coordinate resource usage among projects while maintaining those boundaries.

A group is a provider-native repository namespace, identified by its provider, server, native identity, and full path. GitHub owner namespaces contain repositories; GitLab groups form a nested subgroup tree. Group views aggregate queries recursively across descendants and provide management conversation while preserving independent project identity, authorization, and execution workspaces. A group-level work proposal resolves to an explicit owning project before task creation or dispatch. Project settings and writable operations remain individually scoped.

Canonical identities use stable native identifiers where provided. Store current namespace and repository paths as descriptive metadata, and update them after a provider-side rename or transfer without replacing the local project identity. The namespace tree produces a heterogeneous, read-only presentation view of groups and repositories, using explicit identity and scope keys. Its selection changes the display context only.

Task dependencies are internal to a project. Cross-repository collaboration uses a native issue reference, including the server, repository and issue identity. A project can track an external issue as a prerequisite with an explicit, verifiable required outcome such as merged change or published version availability. Observe that outcome before marking the dependency satisfied. Closure without sufficient evidence requires agent analysis and a maintainer decision. An authorized follow-up issue in another repository becomes a candidate for that repository's own preparation and task graph when registered and matching intake rules. No project-to-project code or configuration reference is required.

## Domain state and ownership

| Conceptual state | Identity and authority |
| --- | --- |
| Connection and namespace | Platform, server and native account, owner or group identity. The provider supplies the current namespace tree and accessible repositories. Credential references are owned by the configured connection. |
| Project | Stable application identity mapped to one native repository identity. The owner controls project registration, local workspace, base branch, context and policy. |
| Issue intake | Provider-native issue identity, observed revision and matching result; explicit or automatic preparation authorization, preparation progress, clarification and linked Tasks. |
| Task | Stable application identity independent of native issue identifiers, requiring at least one Task–Issue association and a validated structured Task Definition in the owning project. |
| Code review | Native PR/MR identity, reviewed candidate, scoped review runs, findings and review publication state. |
| Task–Issue association | Stable link between a Task and a native Issue in the same project; records observed source revision and the acceptance requirements assigned to the Task. |
| Task revision | Immutable Task Definition, source issue revisions and associated coverage, scope, acceptance criteria, prerequisite references and applicable authority. New material user input creates a subsequent revision. |
| Dependency | Stable reference to a local task in the same graph, or a native external issue identity and required external condition. |
| Conversation and message | Group, project or task scope, message identity, author and role, references to proposals and execution provenance. |
| Agent role and run | Reusable role definition and a particular task-bound stage attempt. Records include task revision, assigned capability, context, state, runtime identity, and timestamps. |
| Candidate and evidence | Immutable candidate identity and base revision, captured task and context revisions, verification results, review findings and delivery artifacts. |
| External operation | A durable operation identity and observed native artifact or result for issue, comment, branch, PR/MR, or other authorized action. |
| Owner decision | Scoped proposal or candidate revision, operation intent, destination and exact payload or evidence reference, decision state and applicable authority. A material change supersedes approval. |

GitHub or GitLab owns native issue requirements, issue state, comments, commits, reviews, checks, and PR/MR state. Application owns the independent Task Definition, issue preparation request and state, Task and code review identity, orchestration, status, local dependencies, authorization, revisions, conversations, workflow, evidence and unpublished proposals. Each managed Task maps to one or more stable native issue identities and an immutable structured execution definition derived from observed revisions of native issues. Selecting one or more Issues for preparation authorizes a scoped preparation run over that selected set. The default intake filter requires the connected account as an assignee, matched by native account identity. Label and milestone criteria and optional automatic preparation are project policy. Matching alone does not create a Task. The Planner produces a structured preparation plan describing one or more definitions with kind, title, objective, context, scope, constraints, verifiable acceptance criteria, prerequisite outcomes and expected delivery, together with its native Issue–Task associations and coverage. Related Issues may share a Task and a broad Issue may yield several Tasks. The deterministic coordinator validates coverage, deduplication, identity, authority and dependency acyclicity before admission. Unresolved requirements are reported for clarification. Existing definitions remain distinct from the native issue and are revised explicitly. The harness validates completeness, scope, source revision, authority, dependency validity and readiness; validated definitions are admitted once to the Task backlog or queue according to the authorized preparation action. Missing inputs remain observable preparation requests, rather than runnable tasks. Repeated preparation converges on the same authorized preparation request and associations. The Task Definition is the authoritative execution input, while the Issue remains the authoritative native requirement source. Code review binds to a native PR/MR and exact reviewed candidate independently of issue intake.
When tracked native content changes, classify the changed native fields deterministically. Non-material metadata updates reconcile automatically. A change to requirements or acceptance criteria, issue closure, or loss of enrollment for queued or active work suspends subsequent dispatch and publication until an agent assesses impact and the maintainer chooses whether to replan, continue or cancel. Reconciliation records both the original execution revision and observed remote revision; continued or replanned work receives an explicit authorized revision and current evidence. User requests and feedback guide an agent-authored definition revision. The Application validates the new definition against the current source revision. Any requested native issue edit is a separately authorized provider operation. Preserve unresolved proposals and avoid overwriting concurrent native edits silently. Native issue closure and local completion are independently recorded. Development completion requires verified target-branch integration. Use provider-native identities and typed client operations for reads and writes.

### Workspace folder and file ownership

The maintainer confirmed a simple folder-based workspace. A DevAgents workspace directory contains a small JSON manifest and independent Git repository checkouts. The layout can mirror native server and namespace hierarchy; stable native identifiers recorded in the manifest survive provider renames or transfers. Git ownership and history belong to each checkout.

```text
workspace/
  devagents.workspace.json
  github.com/TedToolkit/Geometry/
    .git/
    AGENTS.md
    docs/
  gitlab.example.com/engineering/manufacturing/Factory/
    .git/
    CONTRIBUTING.md
    docs/
```

The manifest includes a schema version, workspace limits, non-secret managed connection references, registered repository identities and relative checkout paths, and necessary operational overrides. Relative checkout paths make the workspace folder portable. Credentials are reconnected on the destination host as needed. Group hierarchy is projected from provider namespaces. Engineering instructions come from the source repository's conventional documentation. Project Settings exposes source locations and effective context for inspection. Task coordination metadata retains only local relationships, assignment, delivery overrides and native references that the provider does not represent. Issue requirements and native outcomes are read from the provider.

Durable coordinator receipts and state necessary for interrupted execution live in an application-managed local directory, keyed by workspace and repository identity, together with temporary task worktrees and caches. They identify the immutable input revision, candidate and external operation outcomes. The coordinator owns these files and uses atomic writes, durable operation identities and exclusive execution claims to support recovery. Git versions engineering documents and meaningful delivery checkpoints in each owning repository. Caches are rebuildable from the authoritative files, Git and repository provider. Keep secret values in the host credential store. Expose human-readable summaries and paths from the UI. Each repository has one active execution owner across installations. Copying a workspace to a second machine transfers registration and local Git files; provider queries reconstruct observable native state while detailed historical execution records remain on the first installation. Dispatch requires transfer of ownership; define the explicit transfer and protection against overlapping coordinators before automatic operation. The precise file formats, migration, transaction and retention model remain technical design questions.

## Task and workflow lifecycle

The existing repository inspection and issue creation use cases become capabilities of task workflows. Introduce persistent project and task identities, many-to-many Task–Issue associations, task dependency records, lifecycle transitions, conversations, and results before implementing durable automatic dispatch. Keep the native issue and PR/MR state authoritative in the repository providers and record local orchestration state separately as needed for recovery.

A validated Task Definition records a versioned objective, scope, context, constraints, acceptance criteria, prerequisite links, requested result, source revisions, per-Issue acceptance coverage and the policy governing its execution. The scheduler evaluates the queue, dependency graph and current project policy before starting a run. It handles project concurrency, execution capacity and cancellation deterministically. Agents are started for a bounded stage with a particular task version, project context, role and workspace scope. Manual and scheduled discovery submit project-scoped runs whose findings enter the issue proposal and native issue intake and preparation flow. Independent PR/MR review runs use native proposal identity, candidate revision, review context and the same capacity and evidence harness. Their findings can become issue proposals. Review publication and merge authority are separate operations.

### Task coordination

Readiness is an Application decision derived from queue admission, current task revision, valid project registration, resolved required context, project authority, satisfied dependency conditions, and the current execution state. Queue admission requires a validated Task Definition from an authorized manual or automatic Issue preparation request. A Ready task waits until its owning project and the global coordinator have capacity. The coordinator accepts task transitions through a consistent set of commands and records their outcomes. It evaluates the dependency graph on change and before dispatch. Dependency additions are validated against graph cycles and project ownership. Cross-repository prerequisites are evaluated from observed external issue outcomes.

The task lifecycle distinguishes backlog, blocked, ready, running, review, awaiting merge, paused, completed, failed and canceled. The maintainer confirmed that task assignment and progress share this single lifecycle. A queued blocked task can become Ready when its blockers resolve. A Paused task requires an explicit Resume action. Awaiting merge is a durable waiting state with a linked native proposal and latest observed status. It occupies no active agent slot. The coordinator records the reason for waiting. A transition into Running claims the task and creates an execution record before external execution begins. Concurrent user, MCP, CLI and scheduler commands converge on one authoritative coordinator, with a single active execution claim per task and repository ownership checked before dispatch. The application-wide maximum agent count bounds all concurrent AI runs across managed workspaces. Workspace and per-project limits further restrict dispatch. Capacity is reserved before starting a run and released when it ends, including failure or cancellation. Tasks wait when capacity is exhausted. Deterministic synchronization, Git, test execution and UI queries are scheduled separately as appropriate. Coordination across independent installations requires an explicit shared-state and ownership design. Project selection and UI navigation are presentation state and do not control these execution claims.

Pause, cancellation, new requirements, or an unsatisfied prerequisite stop further dispatch. For active execution, persist the requested interruption and observe the resulting stage boundary before treating the task as stopped. Resume and retry evaluate current conditions and recovery information.

### Iterative workflow

The Application chooses a workflow from the task's requested result, project rules, and available agent roles. A stage is a logical responsibility and a run is an individual execution attempt of that stage. The maintainer requires dynamic, plan-driven TDD. The Planner produces a structured, versioned execution plan containing overall acceptance criteria and proof, ordered vertical slices, slice-level tests, candidate review obligations, required skills and known dependencies. The coordinator validates plan scope, ordering and stage capabilities before applying it. Each slice has a stable identity and can have multiple attempts and candidate revisions. A small task can contain one slice; a larger task contains several independently verifiable slices in the same task branch and worktree. Stages are constructed from the plan, including conditional technical or UX design, overall acceptance tests, slice Red/Green/Refactor, final acceptance verification, review and delivery. State transitions and graph changes remain deterministic. Each run records role, plan revision, slice and stage identity, input revision, output and applicable proof. Roles are reusable instructions and capabilities resolved for the selected subscription runtime. Agents invoke the harness within each engineering stage; it executes the scoped tools, records their independent observations and enforces the stage evidence contract. The Developer is responsible for running and satisfying applicable implementation checks before returning a Green or Refactor result. The harness runs on every agent stage and does not constitute an additional verification agent. Standalone deterministic operations such as merge polling and issue linking are recorded as Harness actions.

Agent session allocation is distinct from logical workflow stages. The resolved task policy selects per-task, per-slice, per-role or per-stage assignment. The coordinator records stable runtime session identity and assignment for each AI-requiring stage attempt. A session may be reused across compatible stages under the applicable scope. The default project policy requires the final Reviewer to be a separate session from implementation; a project may explicitly permit self-review. An external Issue Author receives destination-scoped context. Both review modes require identical candidate-bound harness evidence for delivery. A deterministic stage records its harness execution and evidence. The concurrency limit counts active model sessions, while the workflow reports distinct actually used sessions and projected assignments for unfinished stages. Replanning can adjust future allocations. Persist historical run and session provenance unchanged.

For behavioral changes, overarching acceptance tests express the task's expected outcome and run on the initial baseline. Slice-level unit or integration Red evidence binds the slice contract, baseline, test identity, expected failure and observed result. The expected failing assertion is a successful Red stage. Build or infrastructure failure is insufficient proof. Each Green stage demonstrates the relevant slice tests passing on its candidate. Refactoring retains behavior and requires subsequent candidate-specific verification. Run earlier slice regression tests as appropriate and final task acceptance tests on the integrated candidate before final review. Existing valid regression proof can be reused when its applicability is established. Non-behavioral work chooses applicable characterization, regression, documentation or other acceptance evidence. A user-facing change may require an explicitly scoped UX design and visual or accessibility evidence. Design outputs become traceable inputs to later test and review runs.

Human feedback changes a task's description or acceptance criteria or yields an explicit related task. The orchestration layer decides when an active run must pause and which task and context version may subsequently execute. A review that requests changes yields a new candidate iteration with its applicable findings and returns to the earliest affected stage. A scoped plan revision can add or reorder slices when justified. Changed requirements require planning or design, missing behavioral proof requires Red, and an implementation defect returns to Green when existing proof remains sufficient. Applicable harness verification and the configured review mode run against the new candidate. Prior evidence remains available in execution history and is invalidated for delivery readiness when relevant requirements, repository base, candidate or governing context change. Recovery reconciles local run records and native repository artifacts before issuing another remote operation. Each workflow stage records its slice, attempt, plan revision, candidate identity, agent role, concise outcome, detailed structured result, and evidence references. The UI and MCP can query the workflow graph and the details of an individual stage.

Review findings may instead request a separate issue. The coordinator records its source run, scope, blocking relationship, destination native project identity and the proposed outcome. An Issue Author run receives the minimal relevant finding and destination repository instructions, checks duplicates through provider queries and prepares a sanitized issue payload. The harness validates known-secret exclusions, destination identity, source authority, and the registered destination policy. When the destination is not registered, explicit owner approval is mandatory. Record evidence and route the proposal through the authorized native issue operation. A published issue becomes a task preparation candidate when its owning project is registered and its intake rules match. A task is created after authorized preparation and validation. Its native issue identity can also serve as an external dependency. A blocking issue pauses dependent dispatch and leaves the original worktree recoverable until the expected outcome is observed. Non-blocking issues remain separate follow-ups. The destination repository controls its own execution and Git worktree.

### Quality audit and activity digest

The coordinator evaluates configurable project audit triggers from elapsed time and confirmed integrations since the last audit checkpoint. Persist the inspected target revision, triggering completion identities, current audit claim, findings and resulting issue proposal identities. Coalesce overlapping triggers and avoid concurrent audits of the same project. Deterministic repository, build, test and native issue queries collect evidence; an audit agent interprets architecture, engineering principles and risks. Feed evidence-backed, deduplicated findings through the existing Issue Author and native publication flow. Optional automatic queueing still observes the project task policy and integration requirements. Record a new checkpoint when the audit result is durable.

The recent-changes query assembles integrated revisions, issue operations, task changes, audit findings and pending decisions for a specified scope and time range, including the last digest cursor. The agent harness may summarize these recorded facts, with provenance and links preserved. Manual or scheduled digests appear as project or group conversation events. Summary scheduling and project audits are bounded by the agent capacity policy; provider status queries and evidence collection use deterministic services.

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

### Task Git lifecycle and delivery

The coordinator owns one writable Git worktree and task branch for each development task. Role runs share that candidate sequentially with scoped access. The deterministic Git adapter creates a checkpoint commit after a stage with tracked changes, including Red tests, Green implementation, refactoring and corrective work. Checkpoints record stage, run, task revision and commit identity. Evidence-only stages record their outcome against the current commit. Validate the project commit message convention and changed-file scope before committing.

Finalization constructs a single squashed delivery commit from the intended base and reviewed candidate tree. Preserve provenance linking checkpoint commits to the final tree, keep the relevant Git references until the retention policy permits collection, and reverify the actual final candidate and current base as required. Reconcile changed target branches before publication. Serialize repository target-branch updates and automatically update or resolve the isolated candidate within authorized scope when the target changes. Verify and review the new candidate. Escalate material scope conflicts and unsafe or unresolved merges through task chat. Direct commit delivery integrates the final commit into the configured target using an authorized Git update. PR/MR delivery publishes a single-commit branch and draft proposal; when automatic integration is authorized, it becomes ready and merges only after required checks and review. Retain explicit owner overrides for task-specific method and integration approval, and permit project-level automatic integration where configured. Protected branch rules and current authority govern both methods. The delivery effect and merge or direct commit result use durable operation receipts. The maintainer confirmed on 2026-12-18 that development completion requires verified integration into the intended target branch. A published PR/MR remains Awaiting merge until observed merged. After recording confirmed integration, release dependent tasks and remove the task worktree through the Git adapter. Cleanup is retryable and preserves recoverable changes on failure or interruption.

### Merge reconciliation through polling

The coordinator schedules deterministic provider reads for outstanding native delivery artifacts at a default interval of 30 seconds. Each outstanding delivery has a stable provider, repository and PR/MR identity, expected target and reviewed candidate reference, next-check time, last successful observation and reconciliation state. Start polling after publication and reconcile on coordinator startup. A manual refresh advances the next check, and duplicate requests for the same artifact are coalesced. Bound concurrent requests per connection and apply provider rate-limit and transient-error backoff. Keep the last known native state when a check fails. A closed unmerged artifact returns for recovery or an owner decision. No webhook service is required.

Use the already referenced typed clients. Octokit exposes `IPullRequestsClient.Get` and `Merged` and its `PullRequest` model exposes merge status, time and merge commit identity. NGitLab exposes `IMergeRequestClient.GetByIidAsync` and its `MergeRequest` model exposes state, merged time, merge commit and squash commit identities. Verify the observed integration against the expected target and reviewed candidate provenance, accounting for squash and provider merge behavior. Record the native final result and cleanup intent durably so repeated polls or a restart converge on a single completion transition. Consult the [GitHub pull request API](https://docs.github.com/en/rest/pulls/pulls#get-a-pull-request) and [GitLab merge request API](https://docs.gitlab.com/api/merge_requests/#retrieve-a-merge-request) for provider semantics.

### Remote operations and recoverability

External repository operations are modeled as authorized application actions with stable identities. Record intent and target before mutation and record observed results afterwards. If a process stops or a provider request returns an ambiguous result, reconcile the persisted action and repository-native artifacts before repeating it. Issue creation, issue comments, branch publication, and PR/MR creation or updates must be reconciled with the task and existing remote records to avoid duplicates. Repository failures and conflicts become actionable task state and evidence. The coordinator preserves recoverable workspace content and operation history.

The confirmed [delegation policy](../product/design.md#delegation-policy) evaluates independent project capability modes (Disabled, Ask for approval, Automatic within policy), current task lifecycle and scope, task revision, and required evidence at every applicable operation. The maintainer approved autonomous development, TDD, review and draft PR/MR delivery, with approval required by default for publishing issues or comments and merging, direct target-branch commits or closing native artifacts. An owner-approved task override or project policy may permit automatic integration. Approval records bind to the project or task, capability, exact operation destination and payload or reviewed candidate, intended effect and governing revision. Any material change invalidates explicit approval and creates a new decision request. Automatic authority is re-evaluated against current evidence and policy. Agent outputs request actions through Application commands. The coordinator re-evaluates authority before an external mutation, and a pause or revocation prevents subsequent dispatch. The technical approval lifecycle and automation limits require further design.

Project connections use configured native API endpoints and credentials through typed provider clients. Synchronization retrieves changed issues and other relevant state using native pagination and provider capabilities. Native updates made by people or other tools can arrive between agent runs; reconcile those before accepting a candidate or publishing a mutation. Scope all write operations by owning project and current authorization; a permitted action targeting an external issue resolves that destination's independent connection and authority.

Connection onboarding receives a GitHub token or GitLab server URL and token. The provider adapter verifies the account and capabilities and resolves the native API endpoint. The host stores token values using its credential facility, with stable non-secret references in workspace files. Use typed provider clients and an appropriate Git credential adapter for repository operations. Tokens are excluded from workspace commits, agent prompts, remote URLs, operation receipts and logs.

## Engineering instructions

Load the four required repository files at fixed paths using deterministic queries against the selected Git revision. Resolve additional repository-native `AGENTS.md`, `CONTRIBUTING.md`, scoped guidance and explicit document references within the owning project's context. Track each source and surface unresolved material conflicts for an owner decision. Store sufficient revision information to reconstruct which context governed a run. Treat remote issue contents as task input together with its source; application policy and explicit owner authorization govern executable actions. The project supplies engineer-readable standards, while reusable TedToolkit Skills supply role and workflow guidance. Project settings hold operational policy.

Require `docs/principles/README.md`, `docs/architecture/README.md`, `docs/development/commits.md`, `docs/development/verification.md` and `build/verify.ps1`. During project registration, the application checks presence and creates missing templates deterministically in a separate setup candidate. An Agent drafts substantive documents and implements or adapts the script from the existing repository and human direction. The owner approves the setup result before it is integrated through the repository mutation path and ordinary automatic development is enabled. Preserve existing files. Further revisions are agent-authored proposals and Git changes. Resolve the standards from the selected revision. The verification adapter executes the fixed script from the scoped candidate using PowerShell, captures actual exit status and evidence, and avoids AI involvement in command selection or routine execution. Define the script's deterministic arguments and evidence format for targeted and full checks before automatic dispatch. Keep agent prompts and harness contracts versioned, and validate structured outputs against the actual candidate and tool observations. The harness owns session scope, allowed tools, role inputs, resource limits, output schema, context provenance and evidence checks. Repository operations, dependency graph, scheduling, authorization, commits, tests, synchronization and transitions use deterministic application services.

The resolved engineering context identifies relevant instructions and scope, task revision, repository revision, selected Skills, verification obligations, and the policy governing the run. The owner can inspect the contributing sources and correct conflicting or missing guidance before authorizing work. Repository content guides engineering behavior, while the Application's permission evaluation determines whether an external operation may occur. Store context provenance and relevant revision identifiers with the execution record.

## Task–Issue coverage and project setup

Task identities and native Issue identities have independent lifecycles. Persist the many-to-many associations with per-Issue coverage and source revision; preserve historical revisions when changing scope. Preparation is idempotent by authorized request rather than native Issue alone. Set-based preparation asks the Planner to determine suitable independent Task boundaries, including splitting broad Issues or combining related Issues. The preparation plan preserves source revisions, per-Issue acceptance coverage, prerequisites, the rationale for task boundaries and unresolved requirements. Semantic planning is performed by the Planner; deterministic validation checks source and coverage identities, linkage, existing work and graph invariants. The harness performs deterministic validation and deduplication. Prepare only retains validated Tasks in Backlog; Prepare & queue and automatic intake authorize dispatch when ready. The coordinator calculates Issue completion by required association outcomes and current native acceptance evidence; closing an Issue is a separate authorized external operation. A material source change reconciles every affected Task, even if the Issue is linked to several Tasks.

Project setup is a coordinator-owned workflow for registered existing repositories and newly created projects. Native repository creation is an explicit provider operation keyed by the authorized namespace, name, visibility and branch. Reconcile its native identity before registering the local checkout. Setup supports an empty repository by preparing initial project files and engineering context for owner approval and integration. Deterministically inspect required paths, create missing templates, and supply repository observations to the Architect. Project chat collects missing decisions about purpose, architecture, language/toolchain, principles, development verification and commits. The resulting agent-authored files and script pass the configured evidence and owner approval boundaries before integration and dispatch. The Desktop presents setup progress and dialogue; application services own setup state and validation.

## Agent runtime and entry points

Use the installed official agent runtimes under each user's supported subscription and Passenger MCP for supported semantic tooling. DevAgents is a C#/.NET application and supports managed repositories of any language. Resolve engineering language, framework and development constraints from the repository’s fixed documentation paths and execute the fixed verification script independently of language. The Application owns an agent runtime interface (for example, IAgentRuntime) and provider-neutral value contracts. The Infrastructure project implements separate Codex, Claude Code and Antigravity adapters behind that contract, with native SDK/CLI models internal to the corresponding adapter. The contract owns only common operations required by orchestration: inspect installation, authentication and capabilities, start and resume a scoped session, run a structured stage, stream observable events, cancel, observe quota, and return a typed result. Runtime-specific data remains within the associated adapter or diagnostic payload. Store application-level run identity independently of the provider's session identifier. Resolve runtime and model from project role override, application role override, project default and application default in that order. Discover selectable models through the runtime’s supported capabilities. Reuse a session only when its runtime, model and scope are compatible; explicit profile changes affect subsequent attempts and preserve historical provenance. The PR/MR Reviewer is a separate configurable role for read-oriented collaborator review; its candidate-bound evidence and findings have their own lifecycle. Allocation granularity resolves from task, project, workspace and application settings.

```mermaid
flowchart TD
    subgraph Application
        Coordinator["Agent coordinator"] --> Contract["Agent runtime interface"]
    end
    subgraph Infrastructure
        Codex["Codex adapter"]
        Claude["Claude Code adapter"]
        Antigravity["Antigravity adapter"]
    end
    Codex -. implements .-> Contract
    Claude -. implements .-> Contract
    Antigravity -. implements .-> Contract
    Codex --> CodexCLI["Local Codex"]
    Claude --> ClaudeCLI["Local Claude Code"]
    Antigravity --> AgCLI["Local Antigravity"]
```

| Runtime | Documented integration candidate | Usage observation |
| --- | --- | --- |
| Codex | `JKToolKit.CodexSDK` over the installed official `codex app-server` with the user's ChatGPT sign-in. [App-server](https://learn.chatgpt.com/docs/app-server), [authentication](https://learn.chatgpt.com/docs/auth). | App-server account rate-limit read and update events provide quota windows and consumption. |
| Claude Code | Official installed `claude` command in its supported non-interactive mode, with native subscription login and structured event output. [Programmatic execution](https://code.claude.com/docs/en/headless), [integration terms](https://code.claude.com/docs/en/legal-and-compliance). | Official status-line rate-limit observations when available, and structured usage-limit events. [Status-line fields](https://code.claude.com/docs/en/statusline). |
| Antigravity | Official installed `agy` CLI with native Google account plan, headless structured output, or supported agent protocol. [Plans](https://antigravity.google/docs/plans/), [headless mode](https://antigravity.google/docs/cli/headless/). | Machine-readable `agy usage --json` from supported CLI versions. [Quota command](https://antigravity.google/docs/cli/commands/usage/). |

All three subscription runtimes are included in the intended product. These documented integration paths were reviewed on 2026-12-19. Adapter compatibility, subscription eligibility, tool control, cancellation and usage observations are validated incrementally during implementation. Respect each runtime's native authentication mechanisms and terms. A provider adapter must confirm subscription-backed execution and must not select pay-per-token API credentials or paid overage automatically. Usage collection consumes supported deterministic telemetry; when observations are missing or stale, retain their timestamp and expose an unknown or stale state. Respect quota windows independently per provider and account.

Where supported by the repository toolchain, each runtime adapter scopes Passenger MCP to the actual solution or project workspace, and exposes only the capabilities appropriate to the run. Analysis and discovery use read-oriented capabilities; implementation receives the authorized writable worktree. Keep repository credentials and remote publication actions with trusted host services. A worktree is associated with the owning project and candidate or task attempt, preserving the owner's interactive checkout and isolation from other tasks. Runtime disconnects, timeout, cancellation, quota limits and missing prerequisites are reported to the coordinator as structured outcomes. Software handles classified transient failures and quota waiting with bounded retry and backoff; engineering failures use a configurable agent rework budget. Preserve evidence and pause with a specific actionable diagnostic when the budget is exhausted.

The desktop UI, CLI and a future DevAgents MCP server expose common application commands and queries. They share one authoritative task coordinator and durable state. The Desktop process remains alive in the system tray when windows close and hosts the coordinator. CLI and MCP clients attach through a local authenticated transport; the exact transport remains a technical design decision. The proposed MCP surface includes project and task listing, task submission, task status and results, and authorized task control. Long-running work returns a durable task identity so callers can reconnect to progress independently of one invocation.

Entry point adapters accept explicit project or task identity and invoke the same application commands and queries. Task submission returns accepted identity or an actionable validation result. Task queries expose status, readiness explanation, dependencies, workflow summaries and evidence. Task controls include queue, pause, resume, cancellation, retry, requirement revisions and result decisions. MCP access is bounded by the host's authority and the project policy; remote repository writes use the shared application path even when initiated by an external MCP client. The local transport and authentication design should be resolved for the confirmed tray-resident coordinator.

Conversation events retain the group, project, or task scope and the speaking actor's identity and role, including an execution run reference when applicable. Group chat can coordinate priorities through aggregate queries and propose independent repository tasks. Conversation proposals become authorized work through Application task commands. Stage execution, long-running operations, and repository mutations enter the task coordinator. Task conversation and workflow stage details preserve provenance for review and follow-up.

## Desktop presentation and prototype boundary

Avalonia with SukiUI and CommunityToolkit.Mvvm presents application state through a unified title bar, recent-workspace selector, optional native namespace tree, scoped task list and dependency canvas, nested task workflow, detail views and persistent resizable conversation. The task query supports text search, multi-value status filtering and column ordering. These operations are deterministic and can be applied to application queries at scale. Filter and View selection are independent, and a filtered canvas retains relevant prerequisite context. Canvas coordinates, panning and zooming are presentation concerns. Group workflow stage cards by plan, acceptance tests, nested TDD slices and iterations, review, issue coordination, and delivery according to the recorded dynamic plan. Selecting a group or card displays its structured evidence. The window title bar presents clickable workspace, namespace and repository ancestors for every scope and includes the current item when selected. Workspace and group screens query immediate child groups and repositories before their aggregated tasks. The task header presents candidate branch identity from the Git workspace query. The status bar exposes status icons with numeric task counts and tooltips, plus the global active agent claim list. Selecting a claim navigates to its task. The navigation toggle precedes the logo button, which opens the main File and View menu. The workspace name opens a menu of existing windows and recent workspaces. Each workspace has at most one window, which owns its independent view state; selecting an open entry activates that window and selecting a closed entry opens a new window. Recent removal affects only presentation history. Project Issues, Tasks, Reviews, Settings and Setup are tabs within the project view. Issue preparation uses a split action offering Prepare & queue or Prepare only; Issue–Task topology is determined by the Planner and validated by Application services. Reviews reuse the Task list's search, status filter and sorting interaction, and the same selectable workflow group and stage presentation. Review detail presents Workflow, Candidate, Findings and Publication tabs with read-oriented candidate evidence and distinct publication authority. Application and workspace settings and group overview open in separate scoped dialogs. Setting changes dispatch immediately to the relevant application use case. A status-bar pending-decision query aggregates unresolved decisions from all managed workspaces and routes selection to the owning conversation. Icons, tooltips, dialog lifecycle and scroll state are owned by the presentation layer. Workspace windows share application settings, capacity and pending decisions through the same single coordinator. A global action opens or activates the owning workspace window and navigates to the selected task or conversation. Closing a workspace window leaves coordinator lifetime and execution unaffected.

Issue requirements, acceptance conditions, comments and dependency changes are agent-authored proposals based on human conversation and feedback. The presentation displays the provider content and proposed revisions for inspection and explicit approval where policy calls for it. The chat composer supports text requests and a speech-to-text input with transcription preview. Speech recognition and audio capture are presentation/runtime adapters; a transcript enters the same conversation command path as typed text.

The existing prototype implements illustrative presentation models and fixture data under Desktop's `Prototype` namespace. It is a design review aid. The eventual real views bind to application commands, queries, and observable progress. Presentation fixtures remain separate from the domain persistence and workflow contracts defined in this record.

## Review constraints

- A queued task can run only with valid project scope, applicable project policy, and completed prerequisites. A dependency cycle receives an explicit rejection.
- Preserve the project owner's checkout by isolating writable candidates. Bound the tools and credentials available to each run.
- Persist state sufficient to distinguish progress, interruption, failure, review, and completion. Reconcile remote side effects and native identifiers on retry.
- Preserve immutable task and candidate revision provenance for review findings, verification and conversation-driven changes.
- Recoverable failures must leave a comprehensible state and an explicit reason for waiting, retry, cancellation or owner intervention. Concurrency and rework limits must apply consistently to all entry points.
- Keep agent role policy, task scheduling, external write authorization, and evidence verification in the Application boundary. The desktop layer uses presentation-only MVVM.
- Maintain the existing GitHub and custom GitLab integrations and use typed official runtime integration protocols under supported subscription authentication.

Reassess this proposal if projects need shared writable repositories, the application requires independent background execution or multi-user coordination, or provider behavior prevents reliable issue-backed task tracking. This proposal records intended architecture and does not establish implementation completion.

Review the production-state and external-operation design before implementing durable dispatch. Validate the realized module dependencies, graph invariants, synchronization and reconciliation, lifecycle and authorization enforcement, candidate-bound evidence, workspace isolation, concurrency and restart behavior using repository fixtures and controlled integration scenarios on both supported provider types. The selected persistence technology, local transport, remote-state synchronization contracts, and default limits require confirmation in their applicable technical designs.

## Deferred implementation design topics

The [product design review questions](../product/design.md#deferred-implementation-details) identify technical questions to refine as implementation is designed. Native issue ownership, delegation defaults, integration-based development completion and polling-based merge monitoring are confirmed. Tray residency, single active repository ownership, local history, default independent review, deterministic guidance and verification entry points, global capacity, material native-change reconciliation, bounded rework, centralized pending decisions, destination-scoped publishing, evidence-based external dependencies, assignee-default intake, revision-bound approvals and per-role subscription runtime selection are confirmed. One window per workspace, project tabs, manual or automatic Issue preparation with a structured Task Definition, and all three runtime adapters behind an Application interface are confirmed. Refine protocol transport, storage schema, reconciliation and versioning, agent role specifications, scheduling limits, and recovery behavior incrementally within the approved architecture.

| Architecture question | Depends on | Direction to evaluate |
| --- | --- | --- |
| Repository/task synchronization and update conflicts | Confirmed issue ownership, publication authority and polling | Provider-native identity and revision tracking, explicit edit reconciliation, and a defined mapping of remotely published fields. Poll outstanding merges every 30 seconds by default and on demand. Define retry, rate-limit and revision reconciliation behavior. |
| Coordinator process and MCP transport | Tray-resident desktop process, entry-point behavior | One authoritative local coordinator with reconnectable desktop views and authenticated CLI/MCP requests routed to it. Define startup, local transport and shutdown/recovery. |
| File-based state and multiple installations | Single active repository owner and local execution history | Minimal workspace JSON, repository-owned engineering files, scoped durable run/operation files and rebuildable caches. Define atomic writes, migration, backup, retention and cross-device ownership transfer. |
| Repository workspace and delivery operations | Implementation and completion authority | Isolated Git worktrees, explicit base/candidate identities, no direct cross-project writes, and reconciliation before retrying a remote mutation. Define candidate reconciliation and conflict handling for actual provider and Git operations. |
| Agent session, context and stage boundaries | Workflow definitions, conversation behavior and intervention | Runtime-neutral typed execution, task revision and context provenance, and explicit cancellation/continuation rules. Compare session reuse with fresh scoped stages when defining each role. |
| Verification, independent review and rework | Completion semantics, proof obligations and default limits | Candidate-bound recorded evidence and structured findings with bounded iterations. Specify configured verification and review contracts before enabling automatic delivery. |
| Credential handling and execution permissions | Delegation policy and repository connections | Host-controlled credentials, isolated agent execution, independently authorized repository operations, and per-project context resolution. Define the local credential store and MCP authorization model for the chosen host lifetime. |
| Progress, retention and operational recovery | Local state ownership and expected run lifetime | Durable task/run identity, observable progress and resumable outcomes. Define retention of evidence and logs, cancellation and recovery, and capacity or subscription waiting states. |