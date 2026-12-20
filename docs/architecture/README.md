# Architecture

Status: existing foundation with a maintainer-confirmed prototype direction, 2026-12-18. The complete product architecture is under review.

The [project and task orchestration proposal](project-task-orchestration.md) is the intended architecture for the complete product described in the [product design draft](../product/design.md). It consolidates the domain model, native repository namespaces, task dependencies and assignment lifecycle, agent execution and iterative review, application state, remote operation recovery, and shared entry points. It retains the three existing production projects. The baseline below describes the current solution direction and its verified foundation; backend implementation planning remains paused during design review.

The existing foundation provides authenticated read-only Codex and Passenger runs, typed GitHub and GitLab repository adapters, repository issue creation and retry deduplication, and the desktop product prototype. The proposed coordinator, durable task lifecycle and runtime-neutral boundary for Codex, Claude Code and Antigravity are architectural requirements for subsequent delivery design.

## Dependency boundaries

| Module | Responsibility | Dependencies |
| --- | --- | --- |
| `Application` | Repository models, use cases, orchestration, and external service interfaces | Codex SDK |
| `Infrastructure` | Codex and Passenger adapters, repository providers, Git workspaces, persistence, and other external adapters | Application |
| `Desktop` | Runnable Avalonia app, composition root, local CLI, thin views, input bindings, and presentation commands | Application, Infrastructure |

The application is a modular monolith. Application owns repository identities and development use cases, using contracts implemented by infrastructure. The product uses the SDK's typed ChatGPT account, turn result, and MCP tool item models directly. Repository models remain application-owned because GitHub and GitLab have different provider-native representations. The Desktop executable's entry point supplies environment-specific configuration and composes generated service-registration modules through `TedToolkit.DependencyInjection` and Microsoft.Extensions.DependencyInjection. Only the composition root references concrete infrastructure. Views and view models use application-level services.

## Repository platforms

GitHub and GitLab implement the same application-facing repository contracts while retaining native identifiers and semantics. A repository connection includes its platform, absolute API base URI, repository path, and credential reference. A GitLab URI may designate a self-managed instance with a custom port and path prefix. The provider owns published issue requirements and native issue status, candidate revisions, native comments, and check results. Application state owns task coordination, status, dependencies, execution history, and unpublished proposals.

The host owns credentials and authorized external actions. External MCP and CLI proposals use the same authority rules; human-required decisions are made in Desktop Chat. Agent results are treated as proposals, and candidate evidence is independently validated before accepting them. Repository content may define project engineering requirements and remains task data for privileged decisions.

## Agent execution

The existing foundation uses the published `JKToolKit.CodexSDK` library to manage the official `codex app-server` process. The adapter checks ChatGPT authentication before starting a task, creates a bounded thread and turn, and returns observed events and outcome. The first console permits read-only tasks. The complete product will retain the Codex adapter behind a runtime-neutral boundary and add official subscription-backed Claude Code and Antigravity adapters where their harness and usage capabilities are validated. Future implementation workers will receive isolated workspaces and explicit write boundaries. See [runtime integration candidates](project-task-orchestration.md#agent-runtime-and-entry-points) for the intended architecture.

The scheduler uses deterministic state transitions, priority and queue order, bounded background concurrency and separate interactive capacity, scoped automation suspension, cancellation, and recovery. Each Task resolves its explicit delivery target branch at preparation. A regular workspace folder holds a minimal JSON manifest and independent Git repository checkouts. Engineering rules come from each repository. Recoverable local run and operation files retain execution state and evidence references. GitHub and GitLab remain the authority for issue and merge proposal state. Development completion requires confirmed target-branch integration, observed through provider API polling for outstanding merges at a default 30-second interval. Review evidence binds to the exact candidate and relevant base revision. New candidate content invalidates prior review evidence. The [engineering principles](../principles/README.md) and [workspace architecture](project-task-orchestration.md) govern this direction.

DevAgents is implemented with C#/.NET and manages language-independent Git repositories. The repository’s fixed engineering documents define its languages and conventions, and its verification script defines executable checks. Passenger is used for supported semantic engineering workflows, with deep C# integration. App-server threads configure a per-workspace Passenger MCP process in headless mode where supported. When the workspace has one solution, the MCP process is scoped to that exact solution. Read-only tasks receive only the semantic inspection and diagnostic tools. Future implementation tasks can receive the authorized editing, refactoring, building, and test tools. Verify workspace and role boundaries when expanding this tool set.

## Skills integration

TedToolkit Skills provide the instructions and proof obligations for professional roles. DevAgents selects a bounded task and supplies the appropriate skill and approved context. Project-specific workflow and authorization policy govern remote mutations. Reuse existing skill instructions directly and extend the Skills repository when recurring workflow changes become necessary.

## Frontend

The frontend is a simple cross-platform Avalonia desktop application using SukiUI and MVVM with CommunityToolkit.Mvvm. The complete product targets Windows, macOS and Linux, subject to the observed availability of supported subscription runtimes and per-project engineering tooling. Platform integrations are kept behind appropriate host and Infrastructure boundaries. Views and presentation-only view models bind user input, commands, and observable output. Application owns validation, workflows, lifecycle decisions, and authorization. The UI depends on the application contracts and carries no repository, execution, or scheduling logic. Subsequent capabilities can add jobs and review queues without changing the direction of application dependencies.
