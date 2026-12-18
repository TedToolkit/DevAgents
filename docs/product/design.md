# DevAgents product design

Status: Product design draft based on the maintainer-confirmed prototype direction, 2026-12-18. Remaining decisions are listed in this document.

## Product experience

DevAgents is a repository-centric workspace for organizing and delegating software engineering work. A maintainer can organize independent projects into groups, guide their direction through conversation, manage issue backlogs and dependencies, and inspect or intervene in active work. The desired result is a predictable engineering process that increasingly handles routine maintenance and implementation autonomously.

The initial target audience is developers and maintainers using GitHub or GitLab, including self-managed instances. Projects use the maintainer's own Codex subscription and installed Passenger tooling. All requirements below describe the intended complete product; release sequencing is a separate decision.

The desktop prototype is the reference for the interaction model. Its sample repositories, issue numbers, labels, agent replies, workflow results, and settings are illustrative. This document defines production behavior independently of the current implementation.

## User journeys and outcomes

| Situation | User action | Expected outcome |
| --- | --- | --- |
| Connect a repository | Select a provider account or server, browse its native namespaces, register a repository and confirm its workspace. | A project appears in the correct group with its identity, guidance, and execution settings. |
| Understand several repositories | Open a group or subgroup and inspect its aggregate task list, status indicators, or conversation. | The user can identify blocked work, active tasks, and review decisions across its descendant projects. |
| Receive a contributor issue | Open the issue-backed task, analyze the report, clarify requirements, and optionally publish a comment. | An evidence-based description and acceptance criteria clarify whether development can be delegated. |
| Delegate a change | Select or create a task, confirm its eligibility and prerequisites, and authorize execution. | The task progresses through planning, implementation, verification, review and delivery under project policy. |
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
| Task | A unit of work, normally backed by one repository issue, with a description, acceptance criteria, dependencies, eligibility, status, conversation, and result. |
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
- A project settings view presents repository and branch configuration, engineering context, issue eligibility, agent permissions, automatic discovery, and execution limits. Normal onboarding discovers suitable defaults and allows explicit correction.

### Connection and workspace management

- Connection setup identifies the repository provider, Git service instance, and credential selection. The user can inspect connectivity and feature availability, including Codex subscription sign-in and Passenger installation.
- Registering a repository associates its provider-native identity with exactly one DevAgents project. Re-registering a known repository opens its existing project. A remote repository rename or transfer updates the mapped address and namespace while preserving the task history when the repository retains its native identity.
- The namespace tree reflects repositories available under the configured connections, filtered to projects the owner has chosen to manage. The owner can open, register, or remove a project from local management; the repository itself remains under its native provider's control.
- Each project declares its local workspace, development base branch, chosen guidance, and configured build or verification commands. Workspace availability and repository access are visible when they require attention.
- Group-level creation or delegation requires an explicit owning project. Group aggregate views preserve each task's project and issue identity.

## Task and issue management

### Source and ownership

Tasks represent repository issues in the normal workflow. DevAgents synchronizes existing issues, accepts new work from project conversation or manual entry, and can create issues for accepted work. Triage and investigation can begin against an existing issue before implementation is authorized. A stable mapping between the project, issue identity, and task prevents duplicate work.

The task list includes newly received issues, ongoing work, blocked dependencies, review-ready results, and finished work. A provisional local task can hold an owner request or discovery investigation before publication. When a repository issue is created, the existing task acquires that issue reference. Source information, author, native status, and links remain visible. Updates to an issue are reconciled with the local task and active work so the owner can see and resolve conflicting intent.

A user can view and filter all tasks, inspect their dependencies, edit the description and explicit acceptance criteria, and create related tasks from a conversation or review finding. Newly received native repository issues appear in the corresponding project backlog, where the user can request analysis, prepare a proposed comment and decide whether the task is eligible for implementation. The project itself provides discovery, triage, and settings interactions.

### Task requirements

Every task has a title, owning project, description, intended result, and acceptance criteria suitable for its requested work. It can also carry an issue link, priority, labels, context attachments or references, dependency links, and an execution decision. A task may stay in the backlog while its requirements are incomplete. The owner can refine the description and acceptance criteria directly or through the task conversation. The workflow shows which definition governed each execution attempt.

An issue triage action can inspect the issue and relevant code, propose an improved description and acceptance criteria, identify related issues, and draft a native comment. Publishing a comment or updating an issue follows the project's permission to perform that operation. The user can authorize implementation separately from analysis or commenting.

### Status and eligibility

Execution eligibility is independent of status. A project owner defines which issues agents can process, using explicit approval, issue labels, source, task category, or a project-wide policy. The eligibility decision is visible on each task. A task becomes runnable only when its required inputs, authorization, and prerequisites are satisfied.

An issue label is an eligibility signal interpreted under the owning project's policy. Permission to analyze an issue, create or comment on issues, execute writable development, publish a candidate, and merge or close repository artifacts is evaluated independently. Changes to labels or issue content from collaborators are observed and evaluated according to that policy before advancing work.

| State | User meaning |
| --- | --- |
| Backlog | Issue or task exists and awaits preparation or an owner decision. |
| Blocked | A prerequisite, clarification, or external condition is outstanding. |
| Ready | The task is eligible and its prerequisites are satisfied. |
| Running | An agent is handling a stage of the task. |
| Review | The required agent stages have produced a result that awaits an applicable review decision or final delivery action. |
| Completed | The required deliverable and the configured completion conditions are satisfied. |
| Failed | Work requires recovery or a new attempt after an execution or delivery error. |
| Canceled | The owner or authorized policy stopped the task. Its history and existing artifacts remain available. |

```mermaid
stateDiagram-v2
    [*] --> Backlog
    Backlog --> Ready: prepared and eligible
    Backlog --> Blocked: dependency or missing input
    Blocked --> Ready: prerequisites and authority satisfied
    Ready --> Running: assigned to an agent
    Ready --> Blocked: hold or dependency changed
    Running --> Blocked: intervention or missing prerequisite
    Running --> Review: candidate ready
    Running --> Completed: authorized result satisfies completion conditions
    Review --> Ready: changes requested
    Review --> Blocked: prerequisite or authority changed
    Review --> Completed: completion conditions met
    Running --> Failed: recoverable error
    Review --> Failed: delivery or verification error
    Failed --> Ready: retry authorized
    Backlog --> Canceled
    Blocked --> Canceled
    Ready --> Canceled
    Running --> Canceled
    Review --> Canceled
    Failed --> Canceled
```

The state is derived from authoritative task and execution events. Holding execution revokes or suspends eligibility and the scheduler stops dispatching additional work under that authority. A currently running agent receives the appropriate cancellation or pause instruction, and the task records the point at which that instruction became effective. A task status such as Ready represents eligibility and completed prerequisites, while actual dispatch depends on available execution capacity and current authorization. Failed attempts have an inspectable cause and a recoverable result or workspace where available.

Dependencies form an acyclic graph within each project. The UI exposes what a task depends on, which tasks it blocks, and the reason it cannot proceed. Cyclic relationships are rejected with an explanation. External issue links carry their own status and can block a task when the owner requires it.

The user can add, remove, and navigate prerequisite relationships. A dependent task updates its readiness when prerequisites change. For a cross-repository need, the workflow prepares an issue for the destination repository within its permitted scope, links the native issue to the originating task, and tracks the specified external condition. Resolution of an external issue is evaluated against its expected outcome, especially when the issue is closed without delivering the requested change. Each actual code change remains owned by its destination project's task.

### Human intervention

Every task has a dedicated conversation. The user can clarify acceptance criteria, request a change, challenge a decision, or create a follow-up task. A new actionable finding becomes a visible task or a revision of the current task's requirements, with its relationship and execution impact recorded. An agent receives the current authorized task and relevant conversation context at the next appropriate execution boundary. The UI shows when a clarification requires the current attempt to pause and when a dependent task has become eligible.

Task detail provides Description, Acceptance Criteria, Workflow, and Delivery views. Task history preserves revisions to the description and acceptance criteria, state changes, agent activity, findings, and linked results. The workflow diagram shows actual execution stages, the responsible agent, attempt or revision, state, and one-sentence outcome of each stage. Implementation, verification, and review can repeat when a review requests changes. A new candidate revision creates a subsequent iteration while earlier reports and findings remain visible and tied to their own candidate. Select a stage to inspect its complete result, including review findings, verification details, and their resolution. The current review outcome governs delivery readiness. Candidate links, changed files, and PR/MR evidence are available in delivery details.

### Workflow and delivery requirements

The requested result determines the workflow. Analysis and triage tasks can return a report, proposed issue or comment. Discovery tasks return findings and candidate issues. Development tasks ordinarily progress through planning, implementation, verification, review, and delivery. Specialized task workflows may add relevant engineering stages while preserving the same task identity and history.

```mermaid
flowchart TD
    P["Plan and clarify"] --> I["Implement candidate"]
    I --> V["Verify candidate"]
    V --> R["Review candidate and evidence"]
    R -->|"Changes requested"| I
    R -->|"Required findings addressed"| D["Prepare or update delivery"]
    D --> O["Configured completion decision"]
    O -->|"Further changes required"| I
    O -->|"Completion conditions satisfied"| C["Complete task"]
```

- Each stage shows the responsible agent or verification activity, current status, candidate or task revision, concise summary, detailed result, and evidence. The history preserves previous rounds and unresolved or resolved findings.
- Verification runs the configured project checks and records their outcomes against the actual candidate. Review examines requirements, code, tests, architecture and project rules, and records findings. Blocking findings lead to another iteration. A changed candidate receives fresh applicable verification and review.
- Development work produces a scoped candidate in an isolated workspace, and the permitted delivery action creates or updates the linked GitHub PR or GitLab MR. The delivery view shows the native link, base and candidate revision, change summary, test and review results, and required remaining decisions.
- If the task's desired result is a review-ready draft, completion follows its configured acceptance decision. Repository merge and issue closure follow their applicable project policy and native repository status. The application records observed outcomes and distinguishes a proposed result from a verified, published or accepted one.
- Execution limits prevent indefinite rework. When an iteration requires human judgment, exceeds the permitted scope or available capacity, or remains unsuccessful, show the reason and available actions such as clarify, hold, cancel or retry.

## Agents and discovery

Agents execute tasks, including discovery tasks. Their roles describe capabilities that are assigned at execution time. Engineering roles include planning, implementation, review, and discovery. A task workflow selects the appropriate roles and starts runs when needed. The owner can observe active runs and intervene through their task context. Project chat can interpret a maintainer's request and propose work for that backlog.

| Role or activity | Responsibility |
| --- | --- |
| Planner | Establish a scoped objective, relevant evidence, dependencies, and concrete acceptance criteria. |
| Developer | Implement the authorized change while following applicable engineering guidance. |
| Verifier | Execute the configured verification checks and collect candidate-bound evidence. Verification can be a deterministic tool activity. |
| Reviewer | Assess the change and its evidence against the task, project standards, and risks; report individual findings and disposition. |
| Discovery | Identify evidence-backed maintenance opportunities and incoming issue concerns, check for duplicates, and propose work. |

Agent roles use appropriate reusable engineering Skills and project context. The product displays the identified role and run, aggregate active agents, current activity, and outcome. The owner can set execution and concurrency limits for projects and the workspace and can intervene or cancel a task. An unavailable runtime, subscription capacity limit, or interrupted run appears as a meaningful waiting or failure condition with recovery options.

The discovery agent analyzes a project's repository, existing issues, changes, engineering guidelines, and available quality evidence. It identifies actionable findings, checks for duplicates, and proposes or creates issues within project policy. Project chat, manual discovery, and owner-configured schedules submit discovery tasks. These investigation tasks may be local until an actionable repository issue is established. Findings enter the same task backlog and eligibility process as issues from a human. Discovery can create a linked issue in another repository when explicitly authorized. The detailed engineering role instructions and evaluation criteria will be designed separately.

## Conversations and human control

- Group chat can inspect the aggregate backlog, discuss priorities, and propose tasks for an explicitly selected project. Project chat can discuss architecture, active work, maintenance, and incoming issues. Task chat focuses on its requirements, workflow, findings and deliverables.
- Messages retain their scope, author, role, and relevant task or run references. Multiple agent contributions remain separately attributable. Conversation history can be revisited and supplied as relevant context to subsequent task execution.
- Conversational assistance can discuss information, interpret requests, and prepare proposals. Long-running work and repository-changing operations enter the tracked task and authorization flow; a message labeled with an engineering role retains the corresponding provenance, and an active managed agent run is shown when actual task execution begins.
- The user can enter a request and accept a proposed task, revise an existing task, or create a blocking follow-up. A proposal becomes a tracked task or task revision through an authorized application action, with its relationship to the conversation recorded.
- A blocking follow-up appears as a separate task and prerequisite. The original task shows why it is blocked and resumes only after the required outcome and authorization conditions are satisfied.
- The product surfaces requests for clarification, approvals, failure reasons, progress, and completed outcomes without requiring the user to monitor every tool call. Relevant result details, diagnostics, and native artifact links remain available on demand.

## Repository engineering context

Projects can use ordinary repository documentation as engineering context. The owner selects or reviews the paths, scope, and precedence of the rules. DevAgents can discover conventional files including `AGENTS.md`, `README.md`, `CONTRIBUTING.md`, architecture decisions and principles under `docs/`, build instructions, code conventions, and existing project Skills. Teams can keep their existing documentation structure and explicitly configure additional paths. A detected file list and a short context preview make the active sources understandable to the owner.

Engineering guidance has explicit settings scopes. Workspace rules express common architecture, coding, and verification expectations. Native groups and nested GitLab subgroups can supply shared guidance to descendants. Individual project settings supplement these defaults with repository-specific requirements and selected documentation. The effective guidance view identifies every contributing scope and highlights conflicts that require the owner to resolve. The inheritance rules concern engineering context only and preserve independent repository authorization and task ownership.

| Scope | Owner-facing input |
| --- | --- |
| Workspace | Common architecture principles, coding conventions, and verification expectations. |
| Group / subgroup | Engineering guidance shared by repositories in the native namespace and its descendants. |
| Project | Repository-specific architecture, code and verification requirements, workspace and native provider settings, and selected guidance files. |
| Task | The authorized description, acceptance criteria, relevant issue context, and task-specific constraints. |

For every run, DevAgents resolves relevant guidance from the selected repository revision and provides it to the executing agent together with the task. Project policy governs delegation and external writes. Conventional engineering documents guide implementation, verification, and review. The selected guidance and repository revision are recorded with execution evidence so a changed rule can trigger appropriate reassessment.

Suggested conventional documentation for a project includes a product or project overview, engineering principles, current architecture and ADRs, contribution and coding guidelines, and build and verification instructions. These documents remain useful to engineers and ordinary development tooling independently of DevAgents.

## User interfaces

| Surface | Experience |
| --- | --- |
| Project navigation | Compact provider-native group, subgroup, and repository tree. Switch between aggregate group views and individual projects. |
| Group and project chat | Discuss direction, backlog, priorities, findings, or requested work. Distinct agent roles identify their contributions. Proposals become project-scoped tasks after the applicable authorization decision. |
| Task list | View issue-backed work throughout the selected group or project, eligibility, status, dependency summaries, and active agent progress. Filter by state using direct controls, scroll the task list, and open individual work. |
| Task detail | Read and edit Description and Acceptance Criteria, follow iterative agent contributions in Workflow, and inspect Delivery evidence. Analyze an issue and prepare a comment from its task. Converse with the agents, request changes, and create follow-up work. |
| Project actions | Discover repository issues and open project-specific settings directly from the project's own workspace. Untriaged issues appear in its task backlog. |
| Engineering settings | Configure shared workspace rules, native group or subgroup guidance, project-specific requirements and recognized repository documentation. Project settings manage repository and workspace, issue eligibility rules, review policy, discovery, and run limits. |
| MCP and CLI | Access the same project, task, status, result, and authorized control capabilities from compatible tools and automation. |

The main interface keeps compact project navigation, a scrollable task list, and a resizable conversation close together. A unified window title bar contains Back and Forward navigation and workspace-level settings. Opening a group or project scopes the task view and its conversation. Opening a task scopes the conversation to that task and exposes its description, acceptance criteria, workflow, and delivery. Header navigation moves through previously visited views in the current scope, preserving the relevant task, tab or list filter. Selecting a new namespace establishes a new scope; navigating to a new destination after going back replaces the forward history. Workspace, group and project settings open in a separate scoped settings window while preserving the main conversation and task navigation. Status icons, provider logos, and tooltips convey state and context compactly while retaining accessible labels. The status bar summarizes the active scope, ready and running work, blockers, review-ready results, and unsuccessful or canceled work. Project discovery and settings are available within the selected repository's own context. Views emphasize decisions and outcomes. Technical details such as Codex turns, MCP calls, worktree paths, retries, and repository transport requests belong in expandable execution details and diagnostics.

Compact status displays retain accessible names and explanatory tooltips. The task list and conversation scroll independently, and new conversation messages scroll into view when the user is following the latest messages. Progress and pending decisions remain meaningful when one task contains many rounds or a group contains many repositories.

## External entry points

The desktop application is the primary human interface. A local MCP interface enables tools such as Codex to discover projects, list and submit tasks, inspect dependencies and status, obtain results, and make permitted task-control requests. The CLI provides corresponding scriptable operations. Each entry point uses the same project identities, task records, authority and state. Long-running submissions return an identifiable task that callers can query later.

## Authorization and user-visible outcomes

Agents operate within the project owner's configured authorization. The owner can allow issue triage and comments, discovery, issue creation, authorized implementation, candidate publication, or further delivery actions independently. Task-specific grants can narrow the project policy. The UI shows pending decisions, active work, blocked dependencies, failures, and review-ready results. It should make the source of each automated action and its resulting repository artifact clear.

Repository credentials are configured by the user and remain under host control. The application grants the agent the task-specific context and tools it needs. Local code changes are isolated, and repository mutation follows the policy of the owning repository. The user's Codex subscription and installed Passenger are required execution prerequisites. If a repository, runtime, credential or policy becomes unavailable, the affected operation reports the condition and recoverable state.

The complete product is successful when a maintainer can guide several independent repositories from one workspace, understand the backlog and its dependency graph, delegate eligible tasks, and receive verifiable repository outcomes. It should resume recoverable tasks without duplicate issues or candidates, and record a human intervention in a form that changes subsequent agent behavior.

## Product acceptance scenarios

| Scenario | Observable result |
| --- | --- |
| Register GitHub and a self-managed GitLab repository | Each project appears in its native namespace, including nested GitLab subgroups, and has independent settings. |
| Open a namespace with several projects | The aggregate task list and status counts include descendant projects; selecting a task opens its owning project context. |
| Receive, analyze and authorize an issue | Existing issue identity is preserved, the task has usable acceptance criteria, and the requested comment and implementation eligibility remain independently controllable. |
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
| 1 | Task and native issue authority | Determines task identity, field synchronization, conflicts, native issue closure, cross-installation collaboration, and provisional tasks. | Native issues own published task requirements and issue status. DevAgents owns scheduling, eligibility, dependencies, execution history, and local proposals until publication. Explicit reconciliation handles external edits. |
| 2 | Delegation and automation policy | Determines when an issue can enter execution and which remote side effects are authorized. | Owner-configured project policy with separate authority for analysis, discovery, issue creation, comments, implementation, draft delivery, and merge or closure. Use eligibility labels within that policy. |
| 3 | Delivery and completion semantics | Determines whether a development task finishes at a verified draft, accepted review, or merged result and how dependent tasks advance. | Define the required deliverable and completion condition per workflow or task, with explicit handling of verified, published, and accepted results. |
| 4 | Background execution and application lifetime | Determines whether the desktop owns a coordinator or connects to a long-lived local service, and how MCP and CLI attach. | A single durable local coordinator, with the desktop able to reconnect to long-running work. Confirm expected behavior when the main window closes. |
| 5 | Data locality and team collaboration | Determines whether SQLite is sufficient, how different installations coordinate the same issue, and whether team-wide execution locks are needed. | Local durable state as the initial operating model and provider-native issue/PR visibility for collaboration. Establish shared state and execution claims before supporting simultaneous independent coordinators on the same work. |
| 6 | Engineering context precedence and conflict handling | Determines which instructions govern a run and how inherited rules and repository documentation combine. | Workspace, ancestor group, project and scoped repository guidance with source provenance. Explicit project policy controls execution authority; material guidance conflicts prompt an owner decision. |
| 7 | Workflow roles, verification and rework | Determines stage contracts, proof obligations, acceptance, retry limits, and reviewer independence. | Reusable workflow and role definitions based on TedToolkit Skills, project verification commands, and candidate-bound findings. Expose concurrency and rework limits through project policy. |
| 8 | Discovery, issue intake and intervention | Determines scheduled discovery authority, duplicate checking, which findings become issues and when changes or external issue closure pause an active run. | Discovery and explicit investigation produce evidence-backed proposals. Policy governs publication. Accepted requirement changes create a task revision, and external issue changes trigger reconciliation before affected operations advance. |
| 9 | Conversation context and coordination | Determines which messages govern later work and how project, task and multi-role conversations contribute to execution. | Persistent scoped messages with explicit proposal, task and run links. Distinguish conversational advice from accepted work and bind the latter to a task revision. |
| 10 | Onboarding, repository selection and provider synchronization | Determines how users discover and register repositories, where credentials live, and which native updates are monitored. | Register only selected accessible repositories, with connection and workspace verification. Define refresh, reconciliation, conflict presentation, and any native state publication within the authoritative-task decision. |

Illustrative values in the prototype, including `agent-ready`, are available for product review. Actual label defaults, synchronization fields, automatic completion, background lifecycle, concurrency, retry and context-selection settings follow the corresponding decisions.

The desktop prototype exercises these product concepts using illustrative information and local presentation interactions. It is a design review aid and makes no repository or agent calls.
