# Project and task orchestration

- Status: Proposed architecture for product review, 2026-12-18.
- Owner: DevAgents maintainers.
- Scope: project isolation, task ownership and dependency state, agent execution, and interaction surfaces for the complete product.
- Product source: [Product design draft](../product/design.md).
- Direction source: product planning conversation on 2026-12-18.

## Module boundaries

Retain the existing .NET 11 modular monolith and its generated dependency injection composition. Organize the Application module by the product concepts and shared use cases. Desktop hosts presentation entry points and Infrastructure owns external resources. A separate background host can be considered when the required execution lifetime is confirmed.

```mermaid
flowchart TD
    Desktop["Avalonia Desktop / MVVM"] --> Application
    MCP["Local MCP interface"] --> Application
    CLI["CLI"] --> Application
    subgraph Application["Application"]
        Projects["Projects and engineering context"]
        Tasks["Tasks, eligibility, dependencies and conversations"]
        Orchestration["Scheduling, workflows and agent runs"]
        Results["Evidence and delivery"]
        Tasks --> Projects
        Orchestration --> Tasks
        Orchestration --> Results
    end
    Application --> Contracts["External service contracts"]
    Infrastructure --> Contracts
    subgraph Infrastructure["Infrastructure"]
        Repository["Octokit / NGitLab"]
        Runtime["Codex SDK / Passenger MCP"]
        Workspace["Git workspaces"]
        Persistence["Durable state and evidence"]
    end
```

| Boundary | Owns |
| --- | --- |
| Projects | Repository identity, independent project configuration, repository context selection, and policy. |
| Tasks | Issue-backed task identity, intent, prerequisites, eligibility, lifecycle, conversation and result references. |
| Orchestration | Deterministic readiness, run dispatch, cancellation and retry, execution stages, agent role selection, and application of human interventions. |
| Evidence and delivery | Verified outcomes bound to candidate and context revisions, repository result references, and policy-governed publication. |
| Infrastructure | GitHub and GitLab typed clients, Codex SDK runtime, Passenger MCP integration, local Git operations, credential access, persistence, and technical diagnostics. |
| Desktop / MCP / CLI | Input, queries, commands, progress, presentation, and composition over common Application use cases. |

## Project identity and isolation

A project identifies a single independent Git repository by its provider, server and native repository identity. Local workspace locations are subordinate to that project. Project-scoped services receive the explicit project identity, and task ownership and execution records are bound to it. Project configuration, credentials, guidance, task graph, and worktrees have separate scopes. The scheduler may coordinate resource usage among projects while maintaining those boundaries.

A group is a provider-native repository namespace, identified by its provider, server, native identity, and full path. GitHub owner namespaces contain repositories; GitLab groups form a nested subgroup tree. Group views aggregate queries recursively across descendants and provide management conversation while preserving independent project identity, authorization, and execution workspaces. A group-level work proposal resolves to an explicit owning project before task creation or dispatch. Project settings and writable operations remain individually scoped.

Task dependencies are internal to a project. Cross-repository collaboration uses a native issue reference, including the server, repository and issue identity. A project can track an external issue as a prerequisite. An authorized follow-up issue in another repository enters that repository's own task graph when it is registered. No project-to-project code or configuration reference is required.

## Task and workflow lifecycle

The existing repository inspection and issue creation use cases become capabilities of task workflows. Introduce persistent project and task identities, task-to-issue mapping, task dependency records, eligibility decisions, conversations, and results before implementing durable automatic dispatch. Keep the native issue and PR/MR state authoritative in the repository providers and record local orchestration state separately as needed for recovery.

A task records a versioned objective, acceptance criteria, dependency links, requested result, and the authorization governing its execution. The scheduler evaluates the dependency graph and eligibility before starting a run. It handles project concurrency, execution capacity and cancellation deterministically. Agents are started for a bounded stage with a particular task version, project context, role and workspace scope. Manual and scheduled discovery submit project-scoped discovery tasks whose findings feed the same task intake flow.

Human feedback changes a task's description or acceptance criteria or yields an explicit related task. The orchestration layer is responsible for deciding when an active run must pause and which task and context version may subsequently execute. Implementation, verification and review can repeat across candidate revisions. A review that requests changes yields a new implementation iteration with its applicable findings; verification and review run against the new candidate. Prior evidence remains available in execution history and is invalidated for delivery readiness when relevant requirements, repository base, candidate or governing context change. Recovery reconciles local run records and native repository artifacts before issuing another remote operation. Each workflow stage records its iteration, candidate identity, agent role, concise outcome, detailed structured result, and evidence references. The UI and MCP can query the ordered workflow summary and the details of an individual stage.

## Engineering instructions

Use repository-native `AGENTS.md`, documentation, build configuration, contribution guidance, and project-selected conventional paths. Resolve workspace guidance, native ancestor group guidance, project settings, and scoped repository files into the effective context for each task and agent role. Track each source and surface unresolved conflicts for an owner decision. Store sufficient revision information to reconstruct which context governed a run. Treat remote issue contents as task input together with its source; application policy and explicit owner authorization govern executable actions. The project supplies engineer-readable standards, while reusable TedToolkit Skills supply role and workflow guidance. Inherited guidance does not grant repository access or execution authority.

## Agent runtime and entry points

Reuse `JKToolKit.CodexSDK` for authenticated Codex execution and installed Passenger MCP for semantic tooling. Use typed SDK models and library clients in their appropriate boundaries. Store application-level task identity and run state for product continuity across SDK calls. Bind writable execution to a declared project worktree and task authorization.

The desktop UI, CLI and a future DevAgents MCP server expose common application commands and queries. They share one authoritative task coordinator and durable state. An optional local MCP endpoint can be hosted with the desktop process or a single local coordinator. The transport and background lifetime will be chosen after product review. The proposed MCP surface includes project and task listing, task submission, task status and results, and authorized task control. Long-running work returns a durable task identity so callers can reconnect to progress independently of one invocation.

Conversation events retain the group, project, or task scope and the speaking agent's identity and role. Group chat can coordinate priorities through aggregate queries and propose independent repository tasks. Task conversation and workflow stage details preserve provenance for review and follow-up.

## Review constraints

- A task can run only with valid project scope, current eligibility, and completed prerequisites. A dependency cycle receives an explicit rejection.
- Preserve the project owner's checkout by isolating writable candidates. Bound the tools and credentials available to each run.
- Persist state sufficient to distinguish progress, interruption, failure, review, and completion. Reconcile remote side effects and native identifiers on retry.
- Keep agent role policy, task scheduling, external write authorization, and evidence verification in the Application boundary. The desktop layer uses presentation-only MVVM.
- Maintain the existing GitHub and custom GitLab integrations and SDK-based subscription authentication. Use their typed libraries for native operations.

Reassess this proposal if projects need shared writable repositories, the application requires independent background execution or multi-user coordination, or provider behavior prevents reliable issue-backed task tracking. This proposal records intended architecture and does not establish implementation completion.
