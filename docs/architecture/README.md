# Architecture

Status: existing foundation and maintainer-confirmed intended dependency boundaries, 2026-12-20.

The [project and task orchestration proposal](project-task-orchestration.md) is the intended architecture for the complete product described in the [product design draft](../product/design.md). It consolidates the domain model, native repository namespaces, task dependencies and assignment lifecycle, agent execution and iterative review, application state, remote operation recovery, and shared entry points. The baseline below distinguishes the current verified foundation from the intended project dependencies.

The existing foundation provides authenticated read-only Codex and Passenger runs, typed GitHub and GitLab repository adapters, repository issue creation and retry deduplication, and the desktop product prototype. The proposed coordinator, durable task lifecycle and runtime-neutral boundary for Codex, Claude Code and Antigravity are architectural requirements for subsequent delivery design.

## Dependency boundaries

The maintainer approved the intended dependency layout in [ADR-001](../adr/ADR-001-application-contracts-and-composition.md). The runtime-boundary delivery implements this layout; its real model-turn acceptance remains subject to verified included-only account authority. Behavioral constraints, effect attenuation, proof-carrying permits/evidence, and Trusted Computing Base boundaries are governed by [ADR-002](../adr/ADR-002-agent-behavior-constraints.md).

| Module | Responsibility | Direct DevAgents dependencies |
| --- | --- | --- |
| `Application.Contracts` | Client-facing application service interfaces and related values | None |
| `Application` | Domain state, use cases, orchestration, authorization, and outbound service interfaces | Application.Contracts |
| `Infrastructure` | Codex and Passenger adapters, repository providers, Git workspaces, persistence, and other external adapters | Application |
| `Desktop` | Avalonia presentation, window lifecycle, input bindings, and view models | Application.Contracts |
| `DevAgents` | Executable, host configuration, composition root, entry-point selection, process lifetime | Application, Infrastructure, Desktop |

The application remains a modular monolith. Application combines the responsibilities of a domain core and use-case layer and owns the outbound service contracts implemented by Infrastructure. The Desktop library uses the client-facing services through Application.Contracts. The executable composes the generated TedToolkit.DependencyInjection registrations and selects the desktop or Application command-line entry point. Application owns command routing and invokes the same service contracts used by Desktop. Command-line input/output streams are provided by the executable.

Application.Contracts organizes service interfaces in the Services folder and namespace, and provider-neutral data contracts (including enumerations and event payloads) in Dtos. The core reuses these client-facing values where their semantics match. Application organizes domain and use-case code by capability in Agents, Runtimes, EngineeringTools, Repositories and Issues. EntryPoints owns inbound application coordination for the CLI and reuses the core services. Internal domain and outbound-only concepts remain in Application. Codex SDK, Octokit and NGitLab models and local resource implementation details remain within Infrastructure.

## Repository platforms

GitHub and GitLab implement the same application-facing repository contracts while retaining native identifiers and semantics. A repository connection includes its platform, absolute API base URI, repository path, and credential reference. A GitLab URI may designate a self-managed instance with a custom port and path prefix. The provider owns published issue requirements and native issue status, candidate revisions, native comments, and check results. Application state owns task coordination, status, dependencies, execution history, and unpublished proposals.

The host owns credentials and authorized external actions. External MCP and CLI proposals use the same authority rules; human-required decisions are made in Desktop Chat. Agent results are treated as proposals, and candidate evidence is independently validated before accepting them. Repository content may define project engineering requirements and remains task data for privileged decisions.

## Agent execution

The Codex adapter uses the published `JKToolKit.CodexSDK` library to manage the official `codex app-server` process and maps native account, model, quota, events and outcome to neutral application contracts. Native sign-in, account and quota discovery do not require model turns. Dispatch requires current subscription identity, compatible model selection and evidence that additional paid fallback is excluded. The first console permits read-only tasks. The complete product will retain the Codex adapter behind a runtime-neutral boundary and add official subscription-backed Claude Code and Antigravity adapters where their harness and usage capabilities are validated. Future implementation workers will receive isolated workspaces and explicit write boundaries. See [runtime integration candidates](project-task-orchestration.md#agent-runtime-and-entry-points) for the intended architecture.

The scheduler uses deterministic state transitions, priority and queue order, bounded background concurrency and separate interactive capacity, scoped automation suspension, cancellation, and recovery. Each Task resolves its explicit delivery target branch at preparation. A regular workspace folder holds a minimal JSON manifest and independent Git repository checkouts. Engineering rules come from each repository. Recoverable local run and operation files retain execution state and evidence references. GitHub and GitLab remain the authority for issue and merge proposal state. Development completion requires confirmed target-branch integration, observed through provider API polling for outstanding merges at a default 30-second interval. Review evidence binds to the exact candidate and relevant base revision. New candidate content invalidates prior review evidence. Within `Application`, proof-carrying dispatch permits, revision-bound owner approval receipts, candidate-bound stage evidence, and monotonic `AgentEffect` attenuation enforce a small deterministic Trusted Computing Base separated from untrusted proposals ([ADR-002](../adr/ADR-002-agent-behavior-constraints.md)). The [engineering principles](../principles/README.md) and [workspace architecture](project-task-orchestration.md) govern this direction.

DevAgents is implemented with C#/.NET and manages language-independent Git repositories. The repository’s fixed engineering documents define its languages and conventions, and its verification script defines executable checks. Passenger is the code editor and semantic engineering tool for supported engineering workflows, with deep C# integration. The EngineeringTools capability detects its installation independently of subscription runtimes. The runtime adapter uses the same locator when configuring Passenger MCP. App-server threads configure a per-workspace Passenger MCP process in headless mode where supported. When the workspace has one solution, the MCP process is scoped to that exact solution. Read-only tasks receive only the semantic inspection and diagnostic tools. Future implementation tasks can receive the authorized editing, refactoring, building, and test tools. Verify workspace and role boundaries when expanding this tool set.

## Skills integration

TedToolkit Skills provide the instructions and proof obligations for professional roles. DevAgents selects a bounded task and supplies the appropriate skill and approved context. Project-specific workflow and authorization policy govern remote mutations. Reuse existing skill instructions directly and extend the Skills repository when recurring workflow changes become necessary.

## Frontend

The frontend is a simple cross-platform Avalonia desktop application using SukiUI and MVVM with CommunityToolkit.Mvvm. The complete product targets Windows, macOS and Linux, subject to the observed availability of supported subscription runtimes and per-project engineering tooling. Platform integrations are kept behind appropriate host and Infrastructure boundaries. `TedToolkit.DevAgents.Desktop` organizes presentation code into strict MVVM folders with matching namespaces: `Views`, `ViewModels`, `Models`, `Controls`, `Styles`, and `Services` (alongside `Localizations`, `Assets`, and `Prototype` mirroring the same MVVM role folders), keeping only application bootstrap and assembly metadata files at the project root. Views and presentation-only view models bind user input, commands, and observable output. Application owns validation, workflows, lifecycle decisions, and authorization. The UI depends on the application contracts and carries no repository, execution, or scheduling logic. Subsequent capabilities can add jobs and review queues without changing the direction of application dependencies.

## Native AOT readiness

The DevAgents application targets Native AOT readiness on Windows, macOS and Linux. Application and Infrastructure use statically analyzable contracts and source-generated serialization and dependency injection wherever practical. Desktop uses compiled Avalonia bindings. Evaluate dependency compatibility and prove the packaged executable with Native AOT publish and runtime smoke checks before claiming release readiness. Existing dependencies and reflection-based paths require verification as part of that work.
