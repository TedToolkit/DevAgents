# DevAgents product design

Status: Product design draft based on the maintainer-confirmed prototype direction, 2026-12-18. Remaining decisions are listed in this document.

## Product experience

DevAgents is a repository-centric workspace for organizing and delegating software engineering work. A maintainer can organize independent projects into groups, guide their direction through conversation, manage issue backlogs and dependencies, and inspect or intervene in active work. The desired result is a predictable engineering process that increasingly handles routine maintenance and implementation autonomously.

The initial target audience is developers and maintainers using GitHub or GitLab, including self-managed instances. Projects use the maintainer's own Codex subscription and installed Passenger tooling. All requirements below describe the intended complete product; release sequencing is a separate decision.

The desktop prototype is the reference for the interaction model. Its sample repositories, issue numbers, labels, agent replies, workflow results, and settings are illustrative. This document defines production behavior independently of the current implementation.

The [engineering principles](../principles/README.md) establish deterministic software first, harness-governed AI, repository-owned engineering files, independent task worktrees and test-driven delivery.

## User journeys and outcomes

| Situation | User action | Expected outcome |
| --- | --- | --- |
| Connect a repository | Select a provider account or server, browse its native namespaces, register a repository and confirm its workspace. | A project appears in the correct group with its identity, guidance, and execution settings. |
| Understand several repositories | Open a group or subgroup and inspect its aggregate task list, status indicators, or conversation. | The user can identify blocked work, active tasks, and review decisions across its descendant projects. |
| Receive a contributor issue | Open the issue-backed task, analyze the report, clarify requirements, and optionally publish a comment. | An evidence-based description and acceptance criteria clarify whether development can be delegated. |
| Delegate a change | Select or create a task, refine its requirements and prerequisites, and queue it. | An available agent handles the task under project policy. |
| Inspect or intervene | Open the task workflow, select a stage or finding, or discuss a correction in task chat. | The user sees the outcome and evidence, and the approved correction governs subsequent execution. |
| Maintain a project | Request discovery in its conversation or use the project action. | Discovery produces relevant findings and routes accepted issues into the same task backlog. |
| Coordinate from another tool | Submit or query a task through MCP or CLI. | The task and all later progress remain accessible in the same project workspace. |

## Domain relationships

```mermaid
erDiagram
    GROUP o|--o{ GROUP : contains
    GROUP ||--o{ PROJECT : organizes
    PROJECT ||--o{ TASK : owns
    TASK ||--o{ TASK_DEPENDENCY : requires
    TASK ||--o{ TASK_REVISION : records
    TASK ||--o{ RUN : produces
    TASK ||--o{ CONVERSATION : has
    AGENT ||--o{ RUN : executes
    RUN ||--o{ EVIDENCE : records
    TASK ||--o{ DELIVERABLE : produces
```

| Concept | Meaning |
| --- | --- |
| Group | A native repository namespace for aggregated task views, status, and management conversation. GitHub namespaces correspond to repository owners, and GitLab group hierarchies include subgroups. |
| Project | One Git repository, its workspace, remote connection, engineering rules, and delegation policy. |
| Task | A unit of work, normally backed by one repository issue, with a description, acceptance criteria, dependencies, status, conversation, and result. |
| Task dependency | A prerequisite task in the same project, or a tracked external repository issue. Its outcome can unblock dependent work. |
| Task revision | The description, acceptance criteria, relevant dependencies and execution intent as understood at a point in time. |
| Agent | A reusable engineering role and capability configuration. Agents are assigned when a task executes. |
| Run | A particular agent execution attempt with its workspace, events, state, and evidence. A task can have multiple runs. |
| Conversation | A persistent group, project, or task-scoped dialogue that identifies the author and role of each message. |
| Deliverable | An investigation report, issue comment, issue, PR/MR, or other outcome required by a task. |

## Projects and repository boundaries

- A project represents exactly one Git repository. The user can open and operate several projects concurrently.
- The navigation tree mirrors the repository provider's namespace hierarchy. [GitHub organizations and personal accounts](https://docs.github.com/en/get-started/learning-about-github/types-of-github-accounts) own repositories. [GitLab groups and subgroups](https://docs.gitlab.com/user/group/subgroups/) can contain projects and nested subgroups. Group views aggregate tasks recursively across descendant repositories while preserving repository ownership and individual project policy. Source server and native namespace identity distinguish groups from different provider instances. The user selects a project for repository-specific settings and operations. Group conversations can discuss priorities across member projects and propose project-scoped tasks.
- Projects have independent task graphs, execution policies, workspaces, and repository credentials. Cross-repository work creates an issue in the destination repository and links it as an external dependency when required. A task never edits another project's checkout directly.
- The repository connection supports GitHub and custom GitLab instances, including their native issue and PR/MR identities. The user can register a local checkout or select a remote repository to obtain a local workspace.
- A project settings view presents repository and branch configuration, engineering context, task automation, agent permissions, automatic discovery, and execution limits. Normal onboarding discovers suitable defaults and allows explicit correction.

### Connection and workspace management

- Connection setup identifies the repository provider, Git service instance, and credential selection. The user can inspect connectivity and feature availability, including Codex subscription sign-in and Passenger installation.
- Registering a repository associates its provider-native identity with exactly one DevAgents project. Re-registering a known repository opens its existing project. A remote repository rename or transfer updates the mapped address and namespace while preserving the task history when the repository retains its native identity.
- The namespace tree reflects repositories available under the configured connections, filtered to projects the owner has chosen to manage. The owner can open, register, or remove a project from local management; the repository itself remains under its native provider's control.
- Each project declares its local workspace, development base branch, chosen guidance, and configured build or verification commands. Workspace availability and repository access are visible when they require attention.
- Group-level creation or delegation requires an explicit owning project. Group aggregate views preserve each task's project and issue identity.

### File-based workspace and provider connections

The maintainer confirmed a simple folder-based workspace on 2026-12-18. The selected workspace directory contains a small JSON manifest and the independent Git repository checkouts. Directory names can mirror the provider's native hierarchy, including nested groups. The manifest identifies registered repositories, relative checkout paths, non-secret connection references and necessary operational settings. Engineering documentation belongs to each source repository and is versioned through its Git history. Copying or moving the workspace directory preserves repository registration and document ownership; credentials can be reconnected on another device. Recoverable runtime files and temporary worktrees live in a local application-managed directory outside the workspace's source checkouts. The workspace folder opens directly without separate Git initialization.

GitHub connections request a personal access token. GitLab connections request a server URL and personal access token, including a self-managed installation. The connected account and repository access are verified after entry. The workspace stores a credential reference and provider endpoint, with secrets held by the host credential store. The same repository connection is used by issue, PR/MR and Git operations through the appropriate credential mechanism.

## Task and issue management

### Source and ownership

The maintainer confirmed native issue ownership on 2026-12-18. Every published Task corresponds to one GitHub or GitLab issue in its owning repository. The native issue is the authoritative requirements record, and native PRs/MRs are the authoritative delivery artifacts. DevAgents owns its local execution and coordination state.

| Information | Authority |
| --- | --- |
| Title, description, acceptance criteria, native issue status and comments | GitHub or GitLab issue. |
| Task status, dependencies, scheduling, workflow and agent history | DevAgents. |
| PR/MR, commits, native reviews and merge status | GitHub or GitLab. |
| Unpublished task requests, discovery findings and edit proposals | DevAgents until published. |

DevAgents synchronizes existing issues, accepts new work from project conversation or manual entry, and can publish accepted proposals. Triage and investigation can begin against an existing issue before implementation is authorized. A stable native identity prevents duplicate tasks. Edits to published requirements from DevAgents are proposed against the observed issue revision and written through the owning provider under the applicable authority. A failed or conflicting update remains an identifiable local proposal. Native issue closure is an independent observation. Development completion requires confirmed integration into the intended target branch.

The task list includes newly received issues, ongoing work, blocked dependencies, review-ready results, and finished work. A provisional local task can hold an owner request or discovery investigation before publication. When a repository issue is created, the existing task acquires that issue reference. Source information, author, native status, and links remain visible. Updates to an issue are reconciled with the local task and active work so the owner can see and resolve conflicting intent.

A user can view and filter all tasks, inspect their dependencies, edit the description and explicit acceptance criteria, and create related tasks from a conversation or review finding. Newly received native repository issues appear in the corresponding project backlog, where the user can request analysis, prepare a proposed comment and queue implementation. The project itself provides discovery, triage, and settings interactions.

### Task requirements

Every task has a title, owning project, description, intended result, and acceptance criteria suitable for its requested work. It can also carry an issue link, priority, labels, context attachments or references, dependency links, and an execution decision. A task may stay in the backlog while its requirements are incomplete. The owner can refine the description and acceptance criteria directly or through the task conversation. The workflow shows which definition governed each execution attempt.

An issue triage action can inspect the issue and relevant code, propose an improved description and acceptance criteria, identify related issues, and draft a native comment. Publishing a comment or updating an issue follows the project's permission to perform that operation. The user can authorize implementation separately from analysis or commenting.

### Status and task assignment

The maintainer confirmed a single user-facing task lifecycle on 2026-12-18. Tasks enter the Backlog and are queued by the owner or a configured project automation rule. An available agent takes a queued task when its required inputs, prerequisites and project policy permit execution. A task has one execution status. Queue, Pause, Resume, Retry, and Cancel are ordinary task actions.

An optional issue-label rule can queue matching issues automatically under project policy. Other issues stay in Backlog until assigned. Issue labels and task status do not grant repository mutation permissions. The project capability policy governs the operations available to assigned agents. Changes to labels or issue content from collaborators are observed and reconciled with current task state.

| State | User meaning |
| --- | --- |
| Backlog | The issue or task has been recorded and is awaiting assignment. |
| Blocked | A prerequisite, clarification, or external condition is outstanding. |
| Ready | The task is queued and can be dispatched when an agent is available. |
| Running | An agent is handling a stage of the task. |
| Review | A candidate awaits an applicable review decision or delivery preparation. |
| Awaiting merge | A reviewed PR/MR has been published and is waiting for confirmed merge into the target branch. A periodic API check monitors its native state. |
| Paused | The owner paused a queued or active task. Resume re-evaluates readiness and the current workflow. |
| Completed | For development, the verified result has been integrated into the intended target branch. For analysis or other work without code changes, the requested outcome has been delivered and verified. |
| Failed | Work requires recovery or a new attempt after an execution or delivery error. |
| Canceled | The owner or authorized policy stopped the task. Its history and existing artifacts remain available. |

```mermaid
stateDiagram-v2
    state "Awaiting merge" as AwaitingMerge
    [*] --> Backlog
    Backlog --> Ready: queue with prerequisites satisfied
    Backlog --> Blocked: queue with unresolved prerequisite
    Blocked --> Ready: prerequisites and authority satisfied
    Ready --> Running: assigned to an agent
    Ready --> Blocked: dependency or policy changed
    Running --> Blocked: intervention or missing prerequisite
    Running --> Review: candidate ready
    Running --> Completed: non-code result verified or direct commit integrated
    Review --> Ready: changes requested
    Review --> Blocked: prerequisite or authority changed
    Review --> AwaitingMerge: reviewed PR/MR published
    Review --> Completed: direct commit integrated or non-code result verified
    AwaitingMerge --> Completed: merge confirmed
    AwaitingMerge --> Review: candidate changes or PR/MR closed unmerged
    Running --> Failed: recoverable error
    Review --> Failed: delivery or verification error
    Failed --> Ready: retry authorized
    Failed --> Blocked: retry with unresolved prerequisite
    Ready --> Paused: pause
    Blocked --> Paused: pause
    Running --> Paused: interruption observed
    Review --> Paused: pause
    Paused --> Ready: resume and reassess
    Paused --> Blocked: resume with unresolved prerequisite
    Backlog --> Canceled
    Blocked --> Canceled
    Ready --> Canceled
    Running --> Canceled
    Review --> Canceled
    AwaitingMerge --> Canceled
    Failed --> Canceled
    Paused --> Canceled
```

The state is derived from authoritative task and execution events. Pausing stops further dispatch. A currently running agent receives the appropriate cancellation or pause instruction, and the task records the point at which that instruction became effective. Ready represents a task assigned to the queue with satisfied prerequisites. Actual dispatch depends on available execution capacity and current project policy. Blocked and Paused have different causes: a blocked task can advance when its blocker is resolved, and a paused task waits for Resume. Failed attempts have an inspectable cause and a recoverable result or workspace where available.

Dependencies form an acyclic graph within each project. The UI exposes what a task depends on, which tasks it blocks, and the reason it cannot proceed. Cyclic relationships are rejected with an explanation. External issue links carry their own status and can block a task when the owner requires it.

The user can add, remove, and navigate prerequisite relationships. A project-level dependency graph shows tasks as status-labeled nodes, directed links from prerequisites to dependent tasks, and external issue references. Selecting a task opens its details. A dependent task updates its readiness when prerequisites change. For a cross-repository need, the workflow prepares an issue for the destination repository within its permitted scope, links the native issue to the originating task, and tracks the specified external condition. Resolution of an external issue is evaluated against its expected outcome, especially when the issue is closed without delivering the requested change. Each actual code change remains owned by its destination project's task.

### Human intervention

Every task has a dedicated conversation. The user can clarify acceptance criteria, request a change, challenge a decision, or create a follow-up task. A new actionable finding becomes a visible task or a revision of the current task's requirements, with its relationship and execution impact recorded. An agent receives the current authorized task and relevant conversation context at the next appropriate execution boundary. The UI shows when a clarification requires the current attempt to pause and when a queued dependent task is ready.

Task detail provides Description, Acceptance Criteria, Workflow, and Delivery views. Its persistent task header shows clickable namespace and repository breadcrumbs, current execution status, reason for waiting or active stage, and context-sensitive actions such as Queue task, Pause, Resume, Retry, and Refresh merge status. Cancellation is a secondary action. Description and Acceptance Criteria are dedicated to issue requirements; changing tabs leaves task controls available. Task history preserves revisions to the description and acceptance criteria, state changes, agent activity, findings, and linked results. The workflow groups actual stage cards into planning, acceptance tests, TDD slices and rework iterations, review, issue coordination and delivery. Each group displays the relevant agent, state and concise outcome; expand or collapse groups and select an individual card for its detailed findings and evidence. A new candidate revision creates a subsequent iteration while earlier reports and findings remain visible and tied to their own candidate. The current review outcome governs delivery readiness. Candidate links, changed files, and PR/MR evidence are available in delivery details.

### Workflow and delivery requirements

The requested result determines the workflow. Analysis and triage tasks can return a report, proposed issue or comment. Discovery tasks return findings and candidate issues. The maintainer requires test-driven development (TDD) for development and a dynamic workflow generated from the task plan. The Planner analyzes the issue, acceptance criteria, architecture impact, risks and dependencies. A small change may have a single vertical slice; a larger change has several ordered, individually verifiable slices within the same Task and worktree. The plan defines the overall acceptance proof, slice boundaries, applicable tests and review points. The coordinator validates the plan against scope and project policy, constructs the workflow from these stages and permits documented replanning when new evidence changes it. Each engineering stage has an accountable role and task-bound run. Roles reuse the Codex runtime and role-specific instructions. The coordinator evaluates deterministic transition conditions from recorded evidence.

```mermaid
flowchart TD
    P["Plan and clarify"] -->|"Design needed"| X["Technical and/or UX design"]
    P -->|"Scope and slices established"| A["Write overall acceptance tests · Red"]
    X --> A
    A --> T["Next slice · Unit or integration tests · Red"]
    T -->|"Expected failing proof recorded"| I["Slice · Green implementation"]
    I --> F["Slice · Refactor and verify"]
    F --> S["Assess slice result"]
    S -->|"Remaining slice"| T
    S -->|"All planned slices addressed"| V["Run overall acceptance suite"]
    V --> R["Independent review of final candidate"]
    S -->|"Slice correction"| T
    R -->|"Missing proof or implementation correction"| T
    R -->|"Requirements or design changed"| P
    R -->|"Out-of-scope finding"| E["Issue Author prepares separate issue"]
    E -->|"Blocking prerequisite"| B["Wait for linked issue"]
    B --> P
    E -->|"Non-blocking follow-up"| R
    R -->|"Required findings addressed"| D["Prepare or update delivery"]
    D --> O["Confirm integration into target branch"]
    O -->|"Further changes required"| P
    O -->|"Merge or direct integration confirmed"| C["Complete task"]
```

- Overall acceptance tests express externally observable behavior and task acceptance criteria before implementation; the Test Engineer establishes the relevant Red baseline. Slice-level unit or integration tests specify the behavior needed for each vertical slice, record its expected failure, and drive that slice's Green implementation and refactoring. Earlier green proofs remain regression checks as later slices advance. A compilation, fixture, or infrastructure error does not establish a behavioral failure. Final acceptance verification runs the overall criteria and project checks against the integrated candidate. Existing valid failing proof may be reused with provenance. Behavior-preserving maintenance uses characterization and regression proof; documentation, investigation, and design-only work use evidence appropriate to their deliverable.
- The plan preserves slice identity separately from attempts and review-driven revisions. Each new slice and rework round has its own stage evidence and meaningful checkpoint commits. Review may request a correction within a slice, a new slice within the approved scope, or a requirements revision. The workflow preserves the earlier plan, attempts and reasons for adapting. It shows dynamic stage and dependency relationships rather than a fixed pipeline.
- Technical design is conditional on the change's engineering scope. UX/UI design is conditional on user-facing impact, such as a new interaction, layout or accessibility behavior. Its outputs include the user journey, interaction states, acceptance criteria and, when relevant, a prototype or visual reference. The design informs test selection and review. A simple internal refactor does not require this stage.
- Each stage shows the responsible agent, current status, candidate or task revision, concise summary, detailed result, and evidence. The history preserves previous rounds and unresolved or resolved findings. The expected Red test failure is displayed as a successful stage with its failing test result.
- Verification runs the configured project checks and records their outcomes against the actual candidate. Review examines requirements, code, tests, architecture and project rules, and records findings. Blocking findings lead to another iteration. A changed candidate receives fresh applicable verification and review.
- Each development task has one isolated Git worktree and task branch. Red, Green, refactoring and subsequent corrective stages make separate meaningful commits when they change tracked files. Test and review stages that produce only evidence record that evidence. The workflow shows stage commit identities and proof outcomes.
- Deliver through a single squashed commit on the configured target branch or a PR/MR containing one squashed commit. Project Settings selects the default delivery method and automatic integration policy. The owner can specify a different method or explicitly authorize automatic integration for a particular task, subject to repository protection and project capability restrictions. A project capability set to Disabled must be changed by the owner before an applicable task can integrate. An authorized direct commit updates the target branch using the single verified commit; an authorized PR/MR is automatically merged after required review and checks. The delivery view shows the method, policy, stage commits, final candidate, native link and required decisions. Squashing happens before the final candidate is delivered and verified as applicable. Preserve original stage commit identities and associated evidence for inspection.
- The maintainer confirmed on 2026-12-18 that a development task completes only once its verified change is integrated into the target branch. Publishing a draft or approved PR/MR leaves it Awaiting merge. Direct commit delivery completes after the target-branch update has been verified remotely. An issue closure or review approval alone does not establish integration. Prerequisites for development are satisfied when the required change is integrated. Analysis, discovery and other work without code changes complete when their requested result is verified and delivered.
- A coordinator checks each outstanding native PR/MR on a default 30-second polling interval. The user can refresh immediately. Polling uses the configured GitHub or GitLab API connection, works for manual and automatic merges, and consumes no AI run capacity. Display the last successful check, current native status and any connection errors. A temporarily unavailable connection preserves the waiting state and retries with bounded backoff; a closed unmerged PR/MR requires recovery or an owner decision. Polling resumes after restart. Webhook infrastructure is unnecessary for this operating model.
- After merge or direct integration is confirmed and task completion is recorded, remove the isolated task worktree. Retain essential evidence and recoverable Git references. A task awaiting merge retains its worktree. Failed, paused or interrupted tasks retain their candidate until an authorized recovery or disposal decision. Repository issue closure follows its independent authority policy.
- Execution limits prevent indefinite rework. When an iteration requires human judgment, exceeds the permitted scope or available capacity, or remains unsuccessful, show the reason and available actions such as clarify, pause, cancel or retry.

### Review findings outside the task scope

A Reviewer can identify an issue in another repository or an independent issue in the current repository. The coordinator classifies the finding as a blocker or non-blocking follow-up against current acceptance criteria. Within project policy, it creates a proposal for a separate issue-backed task and links the relationship. A blocker suspends further dependent execution until the expected prerequisite is satisfied; a non-blocking finding can be handled independently while the original task progresses.

The Issue Author role receives a scoped finding and destination repository identity. It checks the destination repository's contribution instructions and issue templates, searches for an existing report, prepares a minimal, reproducible description and acceptance criteria, and sanitizes credentials, proprietary source, unrelated information and source-specific details that are unnecessary for the recipient. Deterministic harness checks inspect the proposed payload for known secrets and verify the destination and publication authority. Owner approval is required by the confirmed default before publishing. After publication, the recorded native issue identity becomes the prerequisite or follow-up reference. Each repository retains its own task graph, worktree and capability policy.

## Agents and discovery

Agents execute tasks, including discovery tasks. Their roles describe capabilities that are assigned at execution time. Engineering roles include planning, implementation, review, and discovery. A task workflow selects the appropriate roles and starts runs when needed. The owner can observe active runs and intervene through their task context. Project chat can interpret a maintainer's request and propose work for that backlog.

| Role or activity | Responsibility |
| --- | --- |
| Planner | Establish a scoped objective, relevant evidence, dependencies, and concrete acceptance criteria. |
| Architect / Designer (conditional) | Resolve architecture or interaction decisions and define design constraints and acceptance evidence. A UX Designer handles user-facing design when needed. |
| Test Engineer | Define overall acceptance tests and establish baseline proof, then create unit or integration tests for each planned vertical slice. |
| Developer | Implement the authorized change in Green and perform any justified behavior-preserving refactoring in a subsequent scoped stage. |
| Verifier | Execute the configured verification checks and collect candidate-bound evidence using deterministic tools. |
| Reviewer | Assess the change and its evidence against the task, project standards, and risks; report individual findings and disposition. |
| Delivery Agent | Prepare the evidence summary and proposed or authorized PR/MR operation after required review. |
| Issue Author | Deduplicate and sanitize a scoped finding, follow the destination repository's contribution guidance, and prepare an actionable issue for authorized publication. |
| Discovery | Identify evidence-backed maintenance opportunities and incoming issue concerns, check for duplicates, and propose work. |

Agent roles use appropriate reusable engineering Skills and project context. The product displays the identified role and run, aggregate active agents, current activity, and outcome. Workspace Settings defines a maximum concurrent agent count across projects; Project Settings can restrict concurrency further. A task is queued while the applicable limit or runtime capacity is exhausted. Red, Green, review and other agent stages share these limits, including discovery and analysis agents. Deterministic checks and UI interaction remain responsive independently of model runs. An unavailable runtime, subscription capacity limit, or interrupted run appears as a meaningful waiting or failure condition with recovery options.

The discovery agent analyzes a project's repository, existing issues, changes, engineering guidelines, and available quality evidence. It identifies actionable findings, checks for duplicates, and proposes or creates issues within project policy. Project chat, manual discovery, and owner-configured schedules submit discovery tasks. These investigation tasks may be local until an actionable repository issue is established. Findings enter the same backlog and queue as issues from a human. Discovery can create a linked issue in another repository when explicitly authorized. The detailed engineering role instructions and evaluation criteria will be designed separately.

## Conversations and human control

- Group chat can inspect the aggregate backlog, discuss priorities, and propose tasks for an explicitly selected project. Project chat can discuss architecture, active work, maintenance, and incoming issues. Task chat focuses on its requirements, workflow, findings and deliverables.
- Messages retain their scope, author, role, and relevant task or run references. Multiple agent contributions remain separately attributable. Conversation history can be revisited and supplied as relevant context to subsequent task execution.
- Conversational assistance can discuss information, interpret requests, and prepare proposals. Long-running work and repository-changing operations enter the tracked task and authorization flow; a message labeled with an engineering role retains the corresponding provenance, and an active managed agent run is shown when actual task execution begins.
- The user can enter a request and accept a proposed task, revise an existing task, or create a blocking follow-up. A proposal becomes a tracked task or task revision through an authorized application action, with its relationship to the conversation recorded.
- A blocking follow-up appears as a separate task and prerequisite. The original task shows why it is blocked and resumes only after the required outcome and authorization conditions are satisfied.
- The product surfaces requests for clarification, approvals, failure reasons, progress, and completed outcomes without requiring the user to monitor every tool call. Relevant result details, diagnostics, and native artifact links remain available on demand.

## Repository engineering context

Projects can use ordinary repository documentation as engineering context. The owner selects or reviews the paths, scope, and precedence of the rules. DevAgents can discover conventional files including `AGENTS.md`, `README.md`, `CONTRIBUTING.md`, architecture decisions and principles under `docs/`, build instructions, code conventions, and existing project Skills. Teams can keep their existing documentation structure and explicitly configure additional paths. A detected file list and a short context preview make the active sources understandable to the owner.

Engineering guidance is owned by the source repository. Project Settings discovers and shows the repository's existing rule files, their paths and effective contents. The owner edits those documents through ordinary repository tools and commits them through Git. Workspace and native group views aggregate project information. Shared engineering conventions may be referenced explicitly by each repository's guidance. The effective guidance view identifies contributing files and highlights unresolved conflicts. Operational project settings are reserved for values required by DevAgents, such as local paths, concurrency, task automation and delivery authority.

| Scope | Owner-facing input |
| --- | --- |
| Workspace | Registered repository paths, connections and global execution capacity. |
| Group / subgroup | Native namespace identity and aggregated repository context. |
| Project | Repository-owned principles, architecture, contribution guide and verification documents; local operational settings and selected guidance paths. |
| Task | The authorized description, acceptance criteria, relevant issue context, and task-specific constraints. |

For every run, DevAgents resolves relevant guidance from the selected repository revision and provides it to the executing agent together with the task. Project policy governs delegation and external writes. Conventional engineering documents guide implementation, verification, and review. The selected guidance and repository revision are recorded with execution evidence so a changed rule can trigger appropriate reassessment.

Suggested conventional documentation for a project includes a product or project overview, engineering principles, current architecture and ADRs, contribution and coding guidelines, and build and verification instructions. These documents remain useful to engineers and ordinary development tooling independently of DevAgents.

DevAgents recommends conventional repository paths and discovers equivalent locations through `AGENTS.md`, `CONTRIBUTING.md`, and configured file references. `docs/principles/README.md` records engineering principles, `docs/architecture/README.md` describes current architecture, and `docs/development/commits.md` can describe required commit messages, examples and squash conventions. `docs/development/verification.md` can describe build, test and review expectations. A repository may point to its existing documents or root contribution guide. Commit message generation consumes this guidance; deterministic validation applies to rules that can be expressed mechanically. The desktop presents source paths and read-only guidance previews for inspection. Structured settings are reserved for operational values such as concurrency, delivery method, capability modes, selected repository and explicit execution limits.

## User interfaces

| Surface | Experience |
| --- | --- |
| Project navigation | Compact provider-native group, subgroup, and repository tree. Switch between aggregate group views and individual projects. |
| Group and project chat | Discuss direction, backlog, priorities, findings, or requested work. Distinct agent roles identify their contributions. Proposals become project-scoped tasks after the applicable authorization decision. |
| Task list | View issue-backed work throughout the selected group or project, status, dependency summaries, and active agent progress. Search by issue number, task title and relevant text. Multi-select status filters combine with search, and sortable column headers change ascending or descending order. Independent View selection chooses the list or dependency canvas. The canvas retains the prerequisites of matching tasks and supports panning and zooming. |
| Task detail | Follow clickable namespace and repository breadcrumbs, read and edit Description and Acceptance Criteria, inspect grouped dynamic Workflow stages by plan, acceptance tests, TDD slices, findings and delivery, and inspect Delivery evidence. Select a stage for detailed results. Converse with the agents and request follow-up work. |
| Project actions | Discover repository issues and open project-specific settings directly from the project's own workspace. Untriaged issues appear in its task backlog. |
| Engineering settings | Inspect the repository-owned guidance files and their effective context. Structured settings configure repository and workspace, automatic assignment, agent limits, delivery method and capability policy. |
| MCP and CLI | Access the same project, task, status, result, and authorized control capabilities from compatible tools and automation. |

The main interface keeps compact project navigation, a scrollable task list, and a resizable conversation close together. A unified window title bar contains Back and Forward navigation and workspace-level settings. Opening a group or project scopes the task view and its conversation. Opening a task scopes the conversation to that task and exposes its description, acceptance criteria, workflow, and delivery. Header navigation moves through previously visited views in the current scope, preserving the relevant task, tab or list filter. Selecting a new namespace establishes a new scope; navigating to a new destination after going back replaces the forward history. Workspace, group and project settings open in a separate scoped settings window while preserving the main conversation and task navigation. Status icons, provider logos, and tooltips convey state and context compactly while retaining accessible labels. The status bar summarizes the active scope, ready and running work, blockers, review-ready results, and unsuccessful or canceled work. Project discovery and settings are available within the selected repository's own context. Views emphasize decisions and outcomes. Technical details such as Codex turns, MCP calls, worktree paths, retries, and repository transport requests belong in expandable execution details and diagnostics.

Compact status displays retain accessible names and explanatory tooltips. The task list and conversation scroll independently, and new conversation messages scroll into view when the user is following the latest messages. Progress and pending decisions remain meaningful when one task contains many rounds or a group contains many repositories.

## External entry points

The desktop application is the primary human interface. A local MCP interface enables tools such as Codex to discover projects, list and submit tasks, inspect dependencies and status, obtain results, and make permitted task-control requests. The CLI provides corresponding scriptable operations. Each entry point uses the same project identities, task records, authority and state. Long-running submissions return an identifiable task that callers can query later.

## Authorization and user-visible outcomes

Agents operate within the project owner's configured authorization. The owner can configure issue triage and comments, discovery, issue creation, implementation, candidate publication, or further delivery actions independently. The task can retain the project default, request a narrower policy, or record the owner's scoped integration approval within project capability restrictions. The UI shows pending decisions, active work, blocked dependencies, failures, and review-ready results. It should make the source of each automated action and its resulting repository artifact clear.

### Delegation policy

The maintainer confirmed the default delegation model on 2026-12-18: assigned agents may complete development, TDD, review and draft PR/MR delivery autonomously. Publishing issues or comments and merging PRs/MRs require the owner's approval by default. Each project has a capability policy with three modes: Disabled, Ask for approval, and Automatic within policy. Queuing the task assigns work to an available agent. Each subsequent operation must satisfy its capability mode, current task intent, project limits and the transition's evidence requirements. An approval is scoped to the indicated task, capability and intended action. A discovery agent's own issue creation or an external label change cannot expand its authority. The user may pause or cancel assigned work, and pending decisions and their consequences appear on the relevant task.

| Capability | Confirmed default mode |
| --- | --- |
| Read repository and analyze issues | Automatic after explicit project registration and a scoped analysis request. |
| Scheduled discovery | Disabled until the owner enables a schedule. Findings can remain local proposals. |
| Publish or update issues, publish comments | Ask for approval; the owner can opt into bounded automatic publication. |
| Implement, test, and review in isolated worktrees | Automatic for queued tasks within the agreed scope. |
| Create or update a draft PR/MR | Automatic for an assigned task with the required current evidence. |
| Direct target-branch commit, merge PR/MR and close native issues | Ask for approval by default. The owner may explicitly enable automatic integration per project or task, subject to provider protection and completion requirements. |

Project capabilities are configured once in Project Settings. Task assignment is controlled through its lifecycle and contextual task actions. The UI explains the applicable rule and links to the project policy. Material scope changes return for an owner decision; ordinary stage transitions continue without repeated approvals when the policy allows them. The approval presentation, lifetime, and automation limits require detailed design before implementation.

Repository credentials are configured by the user and remain under host control. The application grants the agent the task-specific context and tools it needs. Local code changes are isolated, and repository mutation follows the policy of the owning repository. The user's Codex subscription and installed Passenger are required execution prerequisites. If a repository, runtime, credential or policy becomes unavailable, the affected operation reports the condition and recoverable state.

The complete product is successful when a maintainer can guide several independent repositories from one workspace, understand the backlog and its dependency graph, delegate queued tasks, and receive verifiable repository outcomes. It should resume recoverable tasks without duplicate issues or candidates, and record a human intervention in a form that changes subsequent agent behavior.

## Product acceptance scenarios

| Scenario | Observable result |
| --- | --- |
| Register GitHub and a self-managed GitLab repository | Each project appears in its native namespace, including nested GitLab subgroups, and has independent settings. |
| Open a namespace with several projects | The aggregate task list and status counts include descendant projects; selecting a task opens its owning project context. |
| Receive, analyze and queue an issue | Existing issue identity is preserved, the task has usable acceptance criteria, and the requested comment and task assignment remain independently controllable. |
| Add a dependency and create a cross-repository follow-up | The dependent task shows its blocker, and the destination repository receives or reuses a linked issue under explicit authority. |
| Submit a development task with a required review | The task yields a verifiable candidate, and the workflow exposes actual stage outcomes and its native candidate reference. |
| Review requests changes | A later implementation iteration addresses the findings; prior candidate, review and verification histories remain inspectable. |
| Owner changes criteria or creates a blocking follow-up during execution | The change is recorded, stale delivery evidence is identified, and the affected task pauses or re-evaluates readiness. |
| Interrupt a run or restart during remote publication | The task can reconcile its execution state and repository artifacts before retrying, avoiding duplicate issues, branches or PR/MRs. |
| Request project discovery | Findings include repository evidence and duplicate checks, and actionable findings enter the issue-backed backlog under project policy. |
| Configure guidance and use multiple entry points | Workspace, group, project and task context are visible, and the UI, CLI and MCP see the same task and authorization decisions. |

## Design decisions for discussion

The following decisions materially affect product behavior or architectural contracts. The discussion recommendations are proposals for owner review rather than adopted requirements. Resolve the first decisions before planning backend delivery.

| Priority | Decision | Why it matters | Recommended direction for discussion |
| --- | --- | --- | --- |
| 4 | Background execution and application lifetime | Determines whether the desktop owns a coordinator or connects to a long-lived local service, and how MCP and CLI attach. | A single durable local coordinator, with the desktop able to reconnect to long-running work. Confirm expected behavior when the main window closes. |
| 5 | Data locality and team collaboration | A regular workspace directory with a minimal JSON manifest and repository-owned engineering files is confirmed. Determine how installations coordinate the same issue and share runtime history. | Local recoverable records and provider-native issue/PR visibility. Establish shared ownership before supporting simultaneous independent coordinators on the same work. |
| 6 | Engineering context precedence and conflict handling | Determines which repository instructions govern a run and how referenced shared or scoped documentation combines. | Resolve the owning repository's guidance and explicit referenced sources with provenance. Explicit project policy controls execution authority; material guidance conflicts prompt an owner decision. |
| 7 | Workflow roles, verification and rework | Dynamic planning, overall acceptance tests, TDD vertical slices and separate issue handling are confirmed. Detailed stage contracts and reviewer independence remain open. | Use plan-defined slices and candidate-bound findings, record revisions, and limit rework through project policy. |
| 8 | Discovery, issue intake and intervention | Determines scheduled discovery authority, duplicate checking, which findings become issues and when changes or external issue closure pause an active run. | Discovery and explicit investigation produce evidence-backed proposals. Policy governs publication. Accepted requirement changes create a task revision, and external issue changes trigger reconciliation before affected operations advance. |
| 9 | Conversation context and coordination | Determines which messages govern later work and how project, task and multi-role conversations contribute to execution. | Persistent scoped messages with explicit proposal, task and run links. Distinguish conversational advice from accepted work and bind the latter to a task revision. |
| 10 | Onboarding, repository selection and provider synchronization | Determines how users discover and register repositories, where credentials live, and which native updates are monitored. | Register only selected accessible repositories, with connection and workspace verification. Define refresh, reconciliation, conflict presentation, and publication within the confirmed native issue ownership model. |

The prototype uses illustrative data for product review. Actual automatic assignment rules, synchronization fields, background lifecycle, concurrency, retry and context-selection settings follow the corresponding decisions.

The desktop prototype exercises these product concepts using illustrative information and local presentation interactions. It is a design review aid and makes no repository or agent calls.
