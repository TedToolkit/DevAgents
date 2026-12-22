# DevAgents product design

Status: Core product design with maintainer-confirmed direction and decisions from 2026-12-18 through 2026-12-21. Standalone collaborator Reviews remains a lower-priority draft. Release sequencing and detailed technical contracts remain for delivery planning.

## Product experience

DevAgents is a repository-centric workspace for organizing and delegating software engineering work. A maintainer can organize independent projects into groups, guide their direction through conversation, manage issue backlogs and dependencies, and inspect or intervene in active work. The desired result is a predictable engineering process that increasingly handles routine maintenance and implementation autonomously.

The initial target audience is developers and maintainers using GitHub or GitLab, including self-managed instances. The complete desktop product targets Windows, macOS and Linux. Available agent runtimes and engineering integrations are detected on each installation and exposed with their actual capabilities. Projects use the maintainer's own supported agent subscription and installed Passenger tooling. All requirements below describe the intended complete product; release sequencing is a separate decision.

DevAgents continues running in the system tray when the last workspace window closes. Each open workspace owns exactly one main window with independent navigation, selected tabs, and conversation context. Task execution, issue synchronization, delivery polling, and scheduled audits continue across all managed workspaces while this process remains running. Selecting another open workspace activates its existing window. Selecting a recent closed workspace opens a separate window, without replacing the current workspace. Explicit Exit stops accepting new work, settles active operations at recoverable boundaries, and releases local execution claims. On the next startup, DevAgents reconciles interrupted work and resumes according to the recorded state and project policy.

The application and each Project provide Pause automation and Resume automation controls. Application-level suspension affects every managed workspace and Project; Project suspension affects that repository only. Issue/PR/MR synchronization, merge observations, historical results, and interactive Chat remain available. The coordinator holds new automated execution and external repository publication or mutation while the effective scope is paused. Active execution stops at a recoverable boundary; an operation already sent to a provider is reconciled. Pending work and decisions remain visible. Resuming the scope re-evaluates current evidence, prerequisites and policy and makes eligible work available again. A separately paused Task retains its explicit pause until the owner resumes that Task. The application and Project suspension indicators display the effective reason and the corresponding resume action.

The desktop prototype is the reference for the interaction model. Its sample repositories, issue numbers, labels, agent replies, workflow results, and settings are illustrative. This document defines production behavior independently of the current implementation.

The maintainer directs work through conversation, decisions and feedback. Agents author all required engineering content, including source code, tests, code comments, engineering documents, issue requirements, acceptance criteria, updates, dependency proposals, comments and discovery findings. The human-facing task record presents the current repository content and proposed changes for inspection and authorization. The user can request revisions by describing the desired result in the task conversation. Native publication follows project policy.

The [engineering principles](../principles/README.md) establish deterministic software first, harness-governed AI, repository-owned engineering files, independent task worktrees and test-driven delivery.

### Confirmation for consequential actions

Use the shared Desktop confirmation dialog for consequential operations, including removing a credential, deleting persisted work, or stopping an active operation when recovery requires meaningful effort. It accepts a localized title, the target identity and expected consequence, the affirmative operation label, and the cancellation label. Destructive actions use the danger style. Cancellation is the default, including Escape and closing the dialog, and the operation proceeds only after explicit confirmation of the unchanged target. Routine navigation and reversible selection remain immediate. Connection removal uses this component. Future consequential operations can reuse it through the same interaction contract.

## User journeys and outcomes

| Situation | User action | Expected outcome |
| --- | --- | --- |
| Create a project | Select a connected provider namespace, repository name, visibility and target branch, then create and initialize it. | The native repository and local checkout are registered, and guided Setup produces the initial engineering documents and verification entry point for approval. |
| Connect a repository | Select a provider account or server, browse its native namespaces, register a repository and confirm its workspace. | A project appears in the correct group with its identity, guidance, and execution settings. |
| Switch workspaces | Select an open or recent workspace from the header menu or open a folder. | An existing window is activated or a new workspace window opens. Other windows retain their navigation and conversation state. |
| Understand several repositories | Open a group or subgroup and inspect its aggregate task list, status indicators, or conversation. | The user can identify blocked work, active tasks, and review decisions across its descendant projects. |
| Receive a contributor issue | Open its Issue detail page, inspect the original report and ask an agent to prepare or revise its Issue Definition. | A persistent structured definition records the requirements, their provenance and outstanding questions, and is available for inspection and task planning. |
| Delegate a change | Select one or more matching Issues and choose Prepare & queue or Prepare only, or enable automatic preparation in Project Settings. | DevAgents obtains current validated Issue Definitions, then the Planner determines independent Task Definitions, Issue coverage and prerequisites. The harness validates the preparation result and the coordinator queues the Tasks or keeps them in Backlog according to the selected action. |
| Inspect or intervene | Open the task workflow, select a stage or finding, or discuss a correction in task chat. | The user sees the outcome and evidence, and the approved correction governs subsequent execution. |
| Maintain a project | Request discovery in its conversation or use the project action. | Discovery produces relevant findings and routes accepted issues into the same task backlog. |
| Coordinate from another tool | Submit or query a task through MCP or CLI. | The task and all later progress remain accessible in the same project workspace. |

## Domain relationships

```mermaid
erDiagram
    GROUP o|--o{ GROUP : contains
    GROUP ||--o{ PROJECT : organizes
    PROJECT ||--o{ ISSUE : owns
    ISSUE ||--o{ ISSUE_DEFINITION_REVISION : records
    ISSUE ||--o{ TASK_ISSUE_LINK : has
    TASK ||--|{ TASK_ISSUE_LINK : covers
    PROJECT ||--o{ TASK : owns
    PROJECT ||--o{ CODE_REVIEW : reviews
    TASK ||--o{ TASK_DEPENDENCY : requires
    TASK ||--o{ TASK_REVISION : records
    TASK ||--o{ RUN : produces
    CODE_REVIEW ||--o{ RUN : produces
    TASK ||--o{ CONVERSATION : has
    ISSUE ||--o{ CONVERSATION : has
    CODE_REVIEW ||--o{ CONVERSATION : has
    AGENT ||--o{ RUN : executes
    RUN ||--o{ EVIDENCE : records
    TASK ||--o{ DELIVERABLE : produces
```

| Concept | Meaning |
| --- | --- |
| Group | A native repository namespace for aggregated task views, status, and management conversation. GitHub namespaces correspond to repository owners, and GitLab group hierarchies include subgroups. |
| Project | One Git repository, its workspace, remote connection, engineering rules, and delegation policy. |
| Issue | A managed project record with its own ID, native Issue reference and observations, versioned Issue Definition, conversation and linked Tasks. |
| Issue Definition | The agent-authored, structured interpretation of a single Issue at an observed native revision, with traceable requirements, acceptance criteria, clarification and revision history. |
| Task | A managed execution unit linked to one or more Issues in its project through their Issue Definition revisions and independently prepared, validated Task Definition. It has dependencies, status, conversation and result. |
| Review | A separate project record with its own ID, associated with a native PR/MR and candidate revisions, including its analysis, findings and publication outcome. |
| Task dependency | A prerequisite task in the same project, or a tracked external repository issue. Its outcome can unblock dependent work. |
| Task revision | The structured, versioned Task Definition, source Issue Definition and native revisions, issue-specific acceptance coverage, dependencies and authorized execution intent. |
| Agent | A reusable engineering role and capability configuration. Agents are assigned when a task executes. |
| Run | A particular agent execution attempt with its workspace, events, state, and evidence. A task can have multiple runs. |
| Conversation | A persistent group, project, Issue, Task or Review-scoped dialogue that identifies the author and role of each message. |
| Deliverable | An investigation report, issue comment, issue, PR/MR, or other outcome required by a task. |

## Projects and repository boundaries
The Welcome screen shows recent Workspaces and Open Folder. No project operations are available until a Workspace is open. Selecting a folder immediately opens the Workspace, discovers Git checkouts concurrently and displays each discovered checkout as it becomes available. Registration and provider observations are loaded afterwards without blocking navigation. Selecting a Git checkout or its linked worktree opens the owning repository as a single-Project Workspace. A discovered local Git checkout without a verified provider Project displays the repository connection flow. An explicit Connect supplies an existing GitHub or GitLab repository address and adds origin when no remote exists. Provider access is requested on demand and a usable Connection unlocks project operation views. The owner can reconnect a shared Connection or bind a Project to another verified Connection. The Project header identifies the selected Git repository and offers direct links to its provider page and local checkout. Workspace and group views present compact, wrapping group and repository buttons. Project Issues shows all synchronized Issues with search, state and number sorting, and dedicated Issue detail pages with native source content, the current Issue Definition, history and linked Tasks. Project Settings persists the intake rules and polling interval immediately. Setup identifies the effective target branch and committed guidance evidence. Unavailable or stale observations remain visible with their status so the owner can reconnect or refresh.


The Project header and compact repository buttons show the native repository description and available provider avatar. Navigation trees use single-line project names and avatars, with full repository descriptions in hover tooltips. GitLab project avatars and GitHub custom repository preview images load with the observed provider metadata. GitHub uses the repository owner avatar when a custom repository image is unavailable. Missing images use the corresponding provider icon. Loading activity is shown by a compact circular indicator beside the current scope title. Typed Issue, Task and Review references remain available in Chat and related-object links.

- A project represents exactly one Git repository. The user can open and operate several projects concurrently.
- The navigation tree mirrors the repository provider's namespace hierarchy. [GitHub organizations and personal accounts](https://docs.github.com/en/get-started/learning-about-github/types-of-github-accounts) own repositories. [GitLab groups and subgroups](https://docs.gitlab.com/user/group/subgroups/) can contain projects and nested subgroups. Group views aggregate tasks recursively across descendant repositories while preserving repository ownership and individual project policy. Source server and native namespace identity distinguish groups from different provider instances. The user selects a project for repository-specific settings and operations. Group conversations can discuss priorities across member projects and propose project-scoped tasks.
- Projects have independent task graphs, execution policies, workspaces, and repository credentials. Cross-repository work creates an issue in the destination repository and links it as an external dependency when required. A task never edits another project's checkout directly.
- The repository connection supports GitHub and custom GitLab instances, including their native issue and PR/MR identities. The user can register a local checkout, select a remote repository to obtain a local workspace, or directly create a new GitHub or GitLab repository and initialize it through Setup.
- A project settings view presents repository and branch configuration, engineering context, task automation, agent permissions, automatic discovery, and execution limits. The Setup tab guides repository onboarding and reconfiguration. Software checks the fixed paths and generates missing template files. An Architect agent examines existing source, documentation and tools, then asks only questions needed to resolve purpose, principles, architecture, language and framework constraints, development rules, build and verification commands, and delivery conventions. The maintainer answers in project chat. The agent drafts the documents and verification entry point for review, and the owner approves them through chat before changes are integrated and normal Task dispatch is enabled. Existing compliant repositories can proceed without repeating setup.

### Connection and workspace management

- Connection setup identifies the repository provider, Git service instance, and credential selection. The user can inspect connectivity and feature availability, including the selected runtime subscription sign-in and Passenger installation.
- Creating a project begins with an explicit owner action specifying a connected provider namespace, repository name, visibility (private by default) and target branch. DevAgents creates the native repository, associates the checkout with its stable identity and opens Setup. An empty repository can receive its initial approved Git content through the setup workflow. The owner provides direction through chat, and agents author the initial repository documents, code scaffolding and verification script when required. Registration, repository creation and setup integration follow their respective authority and provider permission boundaries.
- Registering a repository associates its provider-native identity with exactly one DevAgents project. Re-registering a known repository opens its existing project. A remote repository rename or transfer updates the mapped address and namespace while preserving the task history when the repository retains its native identity.
- The namespace tree reflects repositories available under the configured connections, filtered to projects the owner has chosen to manage. The owner can open, register, or remove a project from local management; the repository itself remains under its native provider's control.
- Each project declares its local workspace, default target branch, required engineering documents, and the fixed verification script. Initialize the Project default from the repository's native default branch and allow the owner to configure it. Workspace availability and repository access are visible when they require attention.
- Group-level creation or delegation requires an explicit owning project. Group aggregate views preserve each task's project and issue identity.

### Repository-local project state and provider connections

On 2026-12-21 the maintainer approved repository-local project storage and manifest-free workspace views in [issue #35](https://github.com/TedToolkit/DevAgents/issues/35). Opening an arbitrary existing folder discovers independent Git repositories and aggregates their projects. Opening a Git checkout or its linked worktree opens the owning project. Nested provider groups are derived from native repository identities. Overlapping workspace views share the same local project's state.

Each registered repository owns a hidden `.devagents/` directory alongside its Git marker. DevAgents initializes a local `.gitignore` containing `*` before saving managed content. A minimal `project.json` holds the stable native identity, local state identity, selected Connection reference and necessary project-specific overrides. Task definitions, Issue observations, and B05 conversations with message-level run provenance are repository-local. Publication coordination remains application-local. Future runs, recoverable execution data and isolated task worktrees use the repository-local boundary as their capabilities are delivered. Engineering guidance remains versioned through the repository's Git history. Directory discovery and task tools exclude managed content and protect it from repository cleanup.

A repository has one active DevAgents execution owner at a time. Copying or moving a repository together with its managed directory preserves its registration and local history. Credentials can be reconnected on another device. Transfer execution ownership before dispatching from the new installation. Shared multi-device execution and history synchronization remain outside the confirmed product boundary.

Application Settings lists reusable GitHub and GitLab account Connections by avatar, display name, username, provider or server, and connection status. Add connection opens the provider chooser and its sign-in flow. Successful authentication retrieves the account profile automatically. Each account row displays a single connection status and a Remove action. Removal requires confirmation of the named account and the effect on linked Projects. Reconnect appears for disconnected accounts. GitHub browser authorization shows the device code and a compact browser action. Desktop connection creation and reconnection require the host credential vault. Multiple scoped credentials for the same native account and endpoint remain supported. GitHub Connections use OAuth Device Flow browser authorization. GitLab Connections request a server URL and personal access token, including a self-managed installation. The connected account is verified when a Connection is created or rotated. The Project header, registration and Project Settings offer account selectors scoped to the compatible provider and server. The header selector displays the selected account avatar and supports search and adding a Connection. The compatible account rows omit redundant provider information. The Issues, Tasks and Reviews tabs are disabled when the Project lacks a verified Connection. Each option displays the verified account profile and connection status. Switching the account verifies repository access before updating the binding. The repository's `.devagents/project.json` stores the selected Connection ID and expected native account, while application-local settings retain the credential reference and the host credential store holds the secret. When a selected Project lacks a usable Connection, Desktop tries compatible connected accounts in catalog order and binds the first account that verifies repository access. If none succeeds, the Project remains disconnected and the owner can add or select an account. The selected Connection supplies authority for issue, PR/MR and Git operations through the appropriate credential mechanism.

### Project object identifiers

Issue, Task and Review are independently addressable objects within each Project. Each type has its own positive integer sequence beginning at 1. The reference combines the type symbol with the number.

| Object | Reference examples |
| --- | --- |
| Issue | `#1`, `#2`, `#3` |
| Task | `&1`, `&2`, `&3` |
| Review | `!1`, `!2`, `!3` |

Numbers are assigned on creation and remain fixed throughout the object's history, including re-analysis, task revisions, retries and new review candidates. Allocated numbers are never reused. A different Project can have the same three references. Within a Project's page or Chat, the reference resolves in that Project. Aggregated views and cross-Project conversations use a qualified reference such as `Geometry/#1`, `Geometry/&1` or `Geometry/!1`, with sufficient namespace and server context to identify the owning Project unambiguously. Lists, details, breadcrumbs, Chat, and linked-object navigation expose these short references consistently.

The Project's Issue and Review numbers are allocated by DevAgents. A provider's native Issue number or PR/MR number is displayed with its platform and native link as separate source information. For example, DevAgents Issue `#1` may correspond to GitHub Issue `#183`. Provider synchronization, repository rename or transfer, and reopening or reconnecting the Project preserve the local reference. Moving execution ownership must preserve the assigned numbers and their relationships. Existing Tasks retain their assigned display numbers as their new integer identities.

## Task and issue management

### Source and ownership

Every Task has an independent, stable project-scoped identifier and at least one source Issue in its owning GitHub or GitLab repository. An Issue may map to several independently deliverable Tasks, and a Task may satisfy requirements from multiple related Issues. A Task has its own structured, agent-authored execution definition derived from validated Issue Definitions and project context. Each Task–Issue association records the exact Issue Definition revision, observed native revision and the acceptance requirements covered by that Task. This supports independent delivery without losing traceability to native requirements. Cross-repository dependencies use native Issue references.

| Information | Authority |
| --- | --- |
| Native title, description, assignees, status, comments and published requirements | GitHub or GitLab Issue. |
| Issue identity, Issue Definition revisions, analysis state, local conversation and Task associations | DevAgents. |
| Task Definition, preparation state, task status, dependencies, scheduling, workflow and agent history | DevAgents. |
| PR/MR, commits, native reviews and merge status | GitHub or GitLab. |
| Unpublished issue, task definition and edit proposals | DevAgents conversation and proposal records until the applicable operation is authorized. |

### Issue detail and Issue Definition

The Project Issues list opens a dedicated Issue detail page identified by its DevAgents reference. The page presents the native Issue's title, number, link, author, assignees, labels, milestone, state, original Markdown and available discussion. Its current analysis state and Task progress are visible. The Definition, Original Issue, Tasks and History sections expose the current structured requirements, source content, linked Tasks with coverage and delivery progress, and previous analysis revisions. The shared Chat panel adopts the Issue scope for questions, clarification and revision requests.

An Issue Definition is a durable, agent-authored structured interpretation of the Issue's requirements. It can be generated or revised independently of Task creation. DevAgents uses the following standardized fields.

| Field | Purpose |
| --- | --- |
| Title and objective | Identify the problem or request and communicate the desired result. |
| Background | Capture relevant motivation, observed behavior and evidence. |
| Requirements | Record individually identifiable requirements with their supporting source references. |
| Scope | Establish included work and explicit boundaries supported by the source. |
| Constraints | Record applicable conditions, dependencies and required preserved behavior, including an explicit delivery target when specified. |
| Acceptance criteria | Describe individually verifiable outcomes and relevant Frame requirements with stable links to the requirements they cover. |
| Open questions | Expose missing information, conflicting requirements and clarification necessary for affected work. |

Each saved definition revision binds to the exact native Issue content and relevant cited discussion, repository context and owner guidance used during analysis. The agent exposes uncertainties and unsupported interpretations for clarification. Application validates the structure, source links and requirement identities. The page indicates when analysis is missing, in progress, ready, needs input or is stale, and shows the evidence and history a maintainer needs to revisit the definition. The maintainer can ask the agent to refine it through Issue Chat. Revising a definition retains earlier versions and their Task associations. Publishing a revised native Issue or comment is a distinct, policy-governed action.

Current validated Issue Definitions provide the input for task planning. If a definition is missing or stale when preparation is requested, the authorized preparation flow first analyzes or refreshes it. A material native change or owner-directed definition change triggers impact assessment and explicit reconciliation for affected Task revisions. Unresolved requirements block their dependent Task proposals while independently complete requirements can proceed under the authorized preparation and queue policy.

### Issue intake and task preparation

DevAgents synchronizes native issues and evaluates intake filters deterministically. By default, the only enabled filter is assignment to the connected repository account, matched using its stable native identity. Project Settings can additionally require labels, milestone or a particular assignee. The Project Issues tab displays all native Issues. Intake rules govern automatic preparation, while explicit manual selection can prepare any fresh, open Issue. Existing conversions retain visible links to their Tasks. Issue eligibility and publication do not by themselves authorize execution.

The owner selects one or more open Issues and chooses **Prepare & queue**. This authorizes a scoped preparation run for the selected set under the available capacity and project policy. The split action's menu also offers **Prepare only**, which retains validated Tasks in Backlog until the owner queues them. DevAgents first obtains a current validated Issue Definition for each selected Issue and supplies the Planner with those revisions, their source snapshots, relevant repository evidence, mandatory engineering guidance and open dependencies. The Planner prepares typed Task Definitions with an objective, scope, constraints, observable acceptance criteria, prerequisites, deliverable and source references. The harness validates each definition's completeness, identity, scope, policy and dependency graph. When validation succeeds, DevAgents creates the authorized Tasks and either queues them subject to prerequisites and capacity or keeps them in Backlog when Prepare only was chosen. The Planner automatically determines the Issue–Task mapping from the selected Issue Definitions and repository evidence. Related Issues that share an independently verifiable outcome may be covered by one Task. A broad Issue may be split into several independent deliveries. Unrelated Issues receive separate Tasks. A substantial but cohesive change remains one Task with multiple TDD slices. The Planner explains its delivery boundaries in the preparation result and Project Chat. Produce per-Issue acceptance coverage and prerequisites for each proposed Task, avoid work already covered by existing Tasks, and identify any requirements that need clarification. The harness validates the definitions and complete coverage of the selected requirements or an explicit unresolved disposition, rejects duplicate or invalid links and cyclic dependencies, and checks the proposed changes against the authorized input scope. The owner can guide or revise analysis or preparation through Issue or Project Chat. The preparation request is visible while the agent works. Missing or conflicting information remains visible as Needs input, and affected Tasks await resolution. Repeated synchronization and retries reuse the corresponding Issue records, valid Issue Definitions, preparation requests and Task links. Further splitting, combining or adding coverage requires an explicit preparation decision or authorized project policy.

Project Settings may enable automatic preparation and queueing for matching issues, optionally narrowed by an additional label. This submits the same set-based preparation and validation flow for eligible new work. Native issue proposals originating from chat, discovery or code review enter Issue intake on publication. An explicit blocking follow-up can authorize preparation as part of its owning task action. Investigation or comment preparation for an Issue can occur independently of task conversion.

### Task Definition

The structured definition defines what the agent must achieve. Its fields are inspectable in the Task Definition and Acceptance tabs. All linked source Issues are separately displayed with native metadata, text, source revision and the acceptance coverage assigned to this Task. The owner guides revisions through task chat; agents draft the content. A Task Definition is valid before dispatch, while the Planner can elaborate its execution plan and TDD slices during the workflow.

| Field | Purpose |
| --- | --- |
| Source identity and revision | Trace each local Issue, its native reference, observed source revision, exact Issue Definition revision, covered requirements and relevant evidence. |
| Title and task kind | Name the work and distinguish implementation, documentation, investigation or other deliverable kinds. |
| Objective and context | State the intended observable outcome and relevant problem evidence. |
| Scope and constraints | Establish included work, required boundaries and applicable repository standards. |
| Acceptance criteria | Specify individually verifiable outcomes and relevant proof obligations. |
| Target branch | The explicit repository branch into which the Task's verified delivery must integrate. Use a specified valid source Issue target when present; otherwise resolve the Project's default branch. |
| Prerequisites | Identify local task and native external issue dependencies, including required outcomes. |
| Deliverable | Describe the expected result, including the applicable delivery method where relevant. |

A Task always has an explicit target branch, independently of its isolated candidate branch. The Planner resolves it during preparation from the native Issue requirements or the Project's default target branch. Clarify conflicting or ambiguous target instructions; only combine Issues when their intended delivery target is compatible. The owner may change the target branch through the Task controls or Chat. Validate the new branch against the repository and policy, record a revised Task Definition, reconcile any existing native delivery, and repeat applicable verification and review against the new target before integration. Branch-specific completion and prerequisites are evaluated against the intended target and expected integrated outcome.

Each accepted Task revision is retained with every linked source Issue Definition and native revision, its acceptance coverage and governing context. Non-material native metadata updates synchronize automatically. Material Issue content changes, Issue Definition changes, closure or loss of intake eligibility while queued or active suspend affected subsequent operations. An agent assesses impact and the owner chooses replan, continue or cancel. Definition revisions preserve prior execution evidence and explicitly reconcile material source changes. Native Issue edits follow their own publication authority.
### Status and task assignment

The maintainer confirmed a single user-facing task lifecycle on 2026-12-18. Tasks enter the queue with a validated Task Definition; a prepared task may remain in Backlog when explicitly deferred by the owner. An available agent takes a queued task when its required inputs, prerequisites and project policy permit execution. A task has one execution status. Queue, Pause, Resume, Retry, and Cancel are ordinary task actions.

Issue intake rules determine eligibility for automatic preparation. Manual selection of fresh, open Issues or an enabled automatic preparation rule authorizes the same preparation and queue admission flow. Task assignment occurs after validation and satisfaction of required prerequisites. Issue metadata and task status do not grant repository mutation permissions. The project capability policy governs operations available to assigned agents. Changes to issue metadata or content from collaborators are observed and reconciled with current task state.

| State | User meaning |
| --- | --- |
| Backlog | A prepared Task awaits a queue decision or explicit continuation. |
| Blocked | A prerequisite, clarification, or external condition is outstanding. |
| Ready | The task is queued and can be dispatched when an agent is available. |
| Running | An agent is handling a stage of the task. |
| Review | A candidate awaits an applicable review decision or delivery preparation. |
| Awaiting merge | A Task with its native candidate published is waiting for integration into the target branch. The UI exposes any remaining check, approval or provider blocker. A periodic API check monitors its native state. |
| Paused | The owner paused a queued or active task. Resume re-evaluates readiness and the current workflow. |
| Completed | For development, the verified result has been integrated into the intended target branch. For analysis or other work without code changes, the requested outcome has been delivered and verified. |
| Failed | Work requires recovery or a new attempt after an execution or delivery error. |
| Canceled | The owner or authorized policy stopped further execution. Recoverable candidate commits, evidence and history remain available; the Task's own unmerged PR/MR is closed and its isolated worktree is cleaned up safely. |

```mermaid
stateDiagram-v2
    state "Awaiting merge" as AwaitingMerge
    [*] --> Backlog: definition prepared, deferred
    [*] --> Ready: definition prepared and queued
    [*] --> Blocked: definition prepared with unresolved prerequisite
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
    Review --> AwaitingMerge: candidate published and waits for integration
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

Queue scheduling is deterministic across all managed workspaces. Tasks have an owner-adjustable priority, with a common default; the owner can direct changes through task or project chat. When a ready task depends on incomplete local prerequisites, those required Tasks inherit the relevant higher scheduling priority so that necessary unblocking work can proceed. Among dispatchable Tasks of the same effective priority, use their original queue order. Dispatch observes global, workspace and project capacity, applicable suspension and runtime availability. A blocked Task consumes no execution slot. Priority changes affect subsequent dispatch and do not interrupt active stages by themselves. The Task list and dependency view expose priority and the reason a Task is waiting.

Dependencies form an acyclic graph within each project. The UI exposes what a task depends on, which tasks it blocks, and the reason it cannot proceed. Cyclic relationships are rejected with an explanation. External issue links carry their own status and an explicit verifiable prerequisite outcome. Observed integration of the expected change or availability of the required version can satisfy the dependency. Native issue closure without sufficient evidence prompts agent analysis and an owner decision and leaves the dependency unresolved.

The user can add, remove, and navigate prerequisite relationships. A project-level dependency graph shows tasks as status-labeled nodes, directed links from prerequisites to dependent tasks, and external issue references. Selecting a task opens its details. A dependent task updates its readiness when prerequisites change. For a cross-repository need, the workflow prepares an issue for the destination repository within its permitted scope, links the native issue to the originating task, and tracks the specified external condition. Resolution of an external issue is evaluated against its expected outcome, especially when the issue is closed without delivering the requested change. Each actual code change remains owned by its destination project's task.

### Human intervention

Every task has a dedicated conversation. The user can clarify acceptance criteria, request a change, challenge a decision, or create a follow-up task. A new actionable finding becomes a visible task or a revision of the current task's requirements, with its relationship and execution impact recorded. An agent receives the current authorized task and relevant conversation context at the next appropriate execution boundary. The UI shows when a clarification requires the current attempt to pause and when a queued dependent task is ready.

Task detail provides Workflow, Definition, Acceptance and Delivery tabs. The window title bar shows the task's clickable ancestor breadcrumbs. The task header shows the explicit target branch, actual task worktree branch when allocated, current execution status, reason for waiting or active stage, and context-sensitive icon actions for Queue task, Pause, Resume, Retry, and Refresh merge status. Cancel is separated on the right and requires explicit confirmation that describes the affected native delivery and local recovery consequences. Definition and Acceptance present the structured execution contract as read-only content, with the source issue shown separately. Primary task controls occupy fixed positions as execution status changes. Dependencies appear as a compact clickable issue list. The task conversation lets the owner request agent-prepared changes. Task history preserves revisions to the requirements, state changes, agent activity, findings, and linked results. The workflow groups actual stage cards into planning, acceptance tests, TDD slices and rework iterations, review, issue coordination and delivery. Vertical slices are nested within their implementation section and may be expanded independently. Each group displays the relevant agents, state and concise outcome and can be selected for its group-level details; select a stage for its detailed findings and evidence. Actor badges distinguish Agent, Harness and Human actions. A new candidate revision creates a subsequent iteration while earlier reports and findings remain visible and tied to their own candidate. The current review outcome governs delivery readiness. Candidate links, changed files, and PR/MR evidence are available in delivery details.

### Workflow and delivery requirements

The requested result determines the workflow. Analysis and triage tasks can return a report, proposed issue or comment. Discovery tasks return findings and candidate issues. The maintainer requires test-driven development (TDD) for development and a dynamic workflow generated from the task plan. The Planner analyzes the issue, acceptance criteria, architecture impact, risks and dependencies. A small change may have a single vertical slice; a larger change has several ordered, individually verifiable slices within the same Task and worktree. The plan defines the overall acceptance proof, slice boundaries, applicable tests and review points. The coordinator validates the plan against scope and project policy, constructs the workflow from these stages and permits documented replanning when new evidence changes it. Stages identify an accountable logical role. The configurable Agent allocation policy maps AI-requiring stages to runtime sessions. The harness is active throughout each agent stage: agents invoke the applicable deterministic tools, the harness captures their results and evaluates whether the recorded evidence satisfies the stage contract. Only standalone deterministic operations such as issue linking and merge polling appear as Harness stages; tests required by Red, Green and Refactor are evidence of the corresponding engineering stage.

```mermaid
flowchart TD
    P["Plan and clarify"] -->|"Design needed"| X["Technical and/or UX design"]
    P -->|"Scope and slices established"| A["Write overall acceptance tests · Red"]
    X --> A
    A --> T["Next slice · Unit or integration tests · Red"]
    T -->|"Expected failing proof recorded"| I["Slice · Green implementation"]
    I --> F["Slice · Refactor with regression proof"]
    F --> S["Assess slice result"]
    S -->|"Remaining slice"| T
    S -->|"All planned slices addressed"| V["Run overall acceptance suite"]
    V --> R["Review final candidate"]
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
- Agents decide implementation details and conditional technical or user-experience design autonomously within the current Task Definition and approved repository standards. The Project's engineering documents may explicitly authorize classes of architectural, public-contract or engineering changes within stated boundaries. If new evidence requires a material change outside the accepted objective, acceptance requirements or those boundaries, or a change to governing engineering rules or proof obligations without prior authority, the Agent proposes the change in task or project Chat and pauses the affected execution until the owner decides. An authorized Task or context revision records the changed boundary before further work. Repository guidance and Task authority remain subject to the separately configured external-operation permission and evidence policy.
- Technical design is conditional on the change's engineering scope. UX/UI design is conditional on user-facing impact, such as a new interaction, layout or accessibility behavior. Its outputs include the user journey, interaction states, acceptance criteria and, when relevant, a prototype or visual reference. The design informs test selection and review. A simple internal refactor does not require this stage.
- Each stage shows the responsible agent, current status, candidate or task revision, concise summary, detailed result, and evidence. The history preserves previous rounds and unresolved or resolved findings. The expected Red test failure is displayed as a successful stage with its failing test result. Stage and delivery views expose structured **Proof Obligation checklists** (showing which required deterministic checks and untouched/frame boundaries passed or remain unsatisfied) and distinguish deterministic **`Verified` (Harness)** evidence from **`Assessed` (Agent)** evaluations.
- Each engineering agent owns the proof required by its stage. The Test Engineer establishes Red through the harness; the Developer runs applicable Green and refactoring checks through the same harness and the acceptance stage checks the complete candidate. The harness records command, outcome and candidate identity and independently enforces transition conditions. Review examines requirements, code, tests, architecture and project rules, and records findings. Blocking findings lead to another iteration. A changed candidate receives fresh applicable evidence and review.
- Record the baseline verification outcomes for the relevant target revision before evaluating the task candidate. Existing unrelated failures may permit continued investigation, development and authorized draft delivery; report them distinctly from failures introduced by the task. A draft may expose incomplete required verification and its blocking reason. Integration requires the current candidate to satisfy every applicable required repository check and provider check, including current native CI when required. A known baseline failure may be accepted only under a previously approved explicit exception that identifies the affected check and failure condition; the candidate must satisfy its conditions and introduce no new or worsened failure. The harness records the baseline, candidate evidence, exception authority and remaining blockers. A pending, unavailable, newly failing or stale required check cannot authorize integration. Provider branch protection remains authoritative. A direct-commit delivery must establish the applicable candidate evidence before updating the target; use the configured proposal delivery path or request a decision when the required native proof is unavailable for direct integration.
- Each executing Task has one isolated Git worktree at its authorized target revision. A Task that creates tracked changes has its own candidate branch; read-oriented Tasks also use their isolated checkout. Red, Green, refactoring and subsequent corrective stages make separate meaningful commits when they change tracked files. Test and review stages that produce only evidence record that evidence. The workflow shows stage commit identities and proof outcomes.
- Deliver through a single squashed commit on the configured target branch or a PR/MR containing one squashed commit. Project Settings selects the default delivery method and automatic integration policy. The owner can specify a different method or explicitly authorize automatic integration for a particular task, subject to repository protection and project capability restrictions. A project capability set to Disabled must be changed by the owner before an applicable task can integrate. An authorized direct commit updates the target branch using the single verified commit; an authorized PR/MR is automatically merged after required review and checks. The delivery view shows the method, policy, stage commits, final candidate, native link and required decisions. Squashing happens before the final candidate is delivered and verified as applicable. Preserve original stage commit identities and associated evidence for inspection.
- The maintainer confirmed on 2026-12-18 that a development task completes only once its verified change is integrated into the target branch. A draft can exist while the Task continues development or assessment. When the Task is waiting for confirmed integration, it enters Awaiting merge and shows any outstanding check or approval blocker. Direct commit delivery completes after the target-branch update has been verified remotely. An issue closure or review approval alone does not establish integration. Prerequisites for development are satisfied when the required change is integrated. Analysis, discovery and other work without code changes complete when their requested result is verified and delivered.
- A coordinator checks each outstanding native PR/MR on a default 30-second polling interval. The user can refresh immediately. Polling uses the configured GitHub or GitLab API connection, works for manual and automatic merges, and consumes no AI run capacity. Display the last successful check, current native status and any connection errors. A temporarily unavailable connection preserves the waiting state and retries with bounded backoff; a closed unmerged PR/MR requires recovery or an owner decision. Polling resumes after restart. Webhook infrastructure is unnecessary for this operating model.
- Cancellation stops future dispatch, publication and integration by the Task. The explicit cancel confirmation authorizes closing only the unmerged native PR/MR created by that Task, subject to the applicable permission and observed provider state. Preserve the candidate commits, any recoverable uncommitted changes, evidence, native references and history before cleaning up the worktree. If candidate preservation or native closure cannot be confirmed, keep the remaining recovery artifacts and expose the pending operation. Reconcile an integration or other external action that happened before cancellation took effect. A canceled Task remains stopped until the owner authorizes a new continuation against current requirements, context and evidence.
- After the Task's completion condition is confirmed and recorded, remove its isolated worktree. Development completion requires confirmed merge or direct integration; read-oriented Task completion requires verified delivery of its requested result. Retain essential evidence and recoverable Git references. A task awaiting merge retains its worktree. Failed, paused or interrupted tasks retain their candidate until an authorized recovery or disposal decision. Repository issue closure follows its independent authority policy. For each Issue, the coordinator requires every Task needed for its acceptance coverage to be complete and verifies the Issue’s own requirements against current evidence before proposing or performing closure. A Task that covers multiple Issues may independently satisfy each Issue's assigned requirements. Partial delivery remains visible without prematurely closing an Issue.
- If the target branch changes or the native delivery develops a Git conflict, automatically attempt to update the isolated candidate and resolve safe conflicts within the current authorized task scope. Re-run applicable harness checks and review the resulting candidate before delivery. Material requirements conflicts and unresolved or unsafe merges require a decision in task chat.
- Execution limits prevent indefinite rework. Software retries transient provider, runtime and network failures with bounded backoff and waits for known subscription capacity. Agents attempt engineering corrections within a configurable task retry or review-round budget. When the budget is exhausted, pause the task and present the diagnostic evidence and available recovery choices in task chat. Material scope or authority decisions also return to the owner.

### Review findings outside the task scope

A Reviewer can identify an issue in another repository or an independent issue in the current repository. The coordinator classifies the finding as a blocker or non-blocking follow-up against current acceptance criteria. Within project policy, it creates a proposal for a separate issue-backed task and links the relationship. A blocker suspends further dependent execution until the expected prerequisite is satisfied; a non-blocking finding can be handled independently while the original task progresses.

The Issue Author role receives a scoped finding and destination repository identity. It checks the destination repository's contribution instructions and issue templates, searches for an existing report, prepares a minimal, reproducible description and acceptance criteria, and sanitizes credentials, proprietary source, unrelated information and source-specific details that are unnecessary for the recipient. Deterministic harness checks inspect the proposed payload for known secrets and verify the destination and publication authority. Both source authority for the follow-up and the registered destination project's publication policy must permit the operation. A destination that is not registered always requires explicit owner confirmation. After publication, the recorded native issue identity becomes the prerequisite or follow-up reference. Each repository retains its own task graph, worktree and capability policy.

## Agents and discovery

Agents execute issue-backed tasks and project-scoped analysis, audit or review runs. Their roles describe capabilities assigned at execution time. A task workflow selects the appropriate roles and starts runs when needed. The owner can observe active runs and intervene through their task or review context. Project chat can interpret a maintainer's request and propose work for the backlog.

### Subscription-backed runtimes

DevAgents offers Codex, Claude Code and Google Antigravity runtime choices where each provider supports official local programmatic execution under the user's own eligible subscription. The user installs and signs in to the selected official agent tool. AI usage is charged by the provider under the user's own plan. DevAgents does not request model API keys or silently fall back to API-key billing. A missing runtime, missing subscription sign-in, exhausted quota or unsupported capability is displayed as a recoverable availability condition. Passenger provides deeper semantic engineering tooling for C# and supported workspaces. DevAgents itself is implemented in C#/.NET; managed repositories may use any language, framework or toolchain. Their own documented constraints and executable verification entry point establish the applicable rules.

Application Settings has Agents, Engineering tools, Appearance and Connections categories. Connections manages reusable application-local provider accounts independently of the open Workspace. The account list shows available and disconnected Connections, with Add connection and per-account Reconnect and Remove actions. Engineering tools detects installed development software such as Passenger independently of subscription runtimes and presents its installation availability and location. Agents selects default runtime and model, global capacity, allocation granularity and per-role runtime/model profiles. Model choices come from the selected installed runtime and account capabilities. Project Settings can override the default profile or individual roles. Resolve project role override, application role override, project default, then application default before allocation. Allocation may be inherited from application through workspace and project to task (per task, TDD slice, role or stage). A change applies to future attempts and a session remains pinned to its runtime and model; incompatible profiles require distinct sessions even under a shared allocation mode. Appearance provides immediate language and system/light/dark theme settings. Interface localization is independent of repository engineering language. Automatic cross-provider fallback requires explicit configuration and is outside the confirmed default.

The status bar displays observed subscription quota consumption and reset information for connected runtimes, with clickable details including the provider, quota window or model group, last observation, and stale or unavailable state. Use provider-supported deterministic usage queries and events. A run's token counters are separate from account quota. Display unknown values explicitly and suspend dispatch for a runtime when the provider reports that its allowed quota has been exhausted.

| Role or activity | Responsibility |
| --- | --- |
| Planner | Establish a scoped objective, relevant evidence, dependencies, and concrete acceptance criteria. |
| Architect / Designer (conditional) | Resolve architecture or interaction decisions and define design constraints and acceptance evidence. A UX Designer handles user-facing design when needed. |
| Test Engineer | Define overall acceptance tests and establish baseline proof, then create unit or integration tests for each planned vertical slice. |
| Developer | Implement the authorized change in Green and perform any justified behavior-preserving refactoring in a subsequent scoped stage. |
| Harness (software) | Run scoped tools when invoked, record candidate-bound evidence and validate each stage's transition criteria. |
| Reviewer | Assess the change and its evidence against the task, project standards, and risks; report individual findings and disposition. |
| PR/MR Reviewer | Independently analyze a collaborator’s exact native candidate with read-oriented tools, prepare structured findings and a verdict, and propose native review publication under project policy. |
| Delivery Agent | Prepare the evidence summary and proposed or authorized PR/MR operation after required review. |
| Issue Author | Deduplicate and sanitize a scoped finding, follow the destination repository's contribution guidance, and prepare an actionable issue for authorized publication. |
| Discovery | Identify evidence-backed maintenance opportunities and incoming issue concerns, check for duplicates, and propose work. |

Agent roles use appropriate reusable engineering Skills and project context. The product displays the identified role and run, aggregate active agents, current activity, and outcome. Application Settings defines the global maximum concurrent background Agent count across all managed workspaces. Workspace and Project Settings may enforce lower background limits within their scopes. Tasks remain queued when an applicable limit or runtime capacity is exhausted. Red, Green, review and other agent stages share these limits, including discovery and analysis agents. Deterministic checks and UI interaction remain responsive independently of model runs. Interactive Chat requests that require AI use a dedicated interactive capacity pool, with one concurrent interactive Agent by default across the application. Interactive Agents are outside the configured global, workspace and Project background Agent limits. The application may configure the interactive limit independently. Interactive requests wait if that pool or their runtime subscription capacity is exhausted. Long-running execution delegated through Chat enters the ordinary background Task and review scheduling flow. Display background occupancy and interactive usage distinctly, and observe runtime subscription quotas across both pools. Deterministic Chat queries and existing result inspection require no Agent slot. An unavailable runtime, subscription capacity limit, or interrupted run appears as a meaningful waiting or failure condition with recovery options.

### Configurable agent allocation

The maintainer requires a configurable mapping between logical workflow stages and actual agent sessions. Workspace Settings defines a default, Project Settings can override it, and the task can record a specific allocation policy. Independent final review is enabled by default. Project Settings may allow the implementing session to review its own work; mandatory harness evidence remains the same for either choice. The proposed default allocation is Per TDD slice. Each mode retains stage-level evidence and the same deterministic transition contracts.

| Mode | Agent allocation granularity |
| --- | --- |
| Per task | A reusable main agent session handles the task's AI-requiring stages and changes role as necessary. |
| Per TDD slice | A session handles each vertical slice's AI-requiring stages. Planning, overall acceptance and delivery may use separate sessions. |
| Per role | Reuse a session for each engineering role across the task's slices. |
| Per stage | Start a fresh scoped agent session for each AI-requiring stage and its attempt. |

Project policy requires a separate independent reviewer by default, regardless of main allocation mode, and may explicitly permit self-review. A destination-scoped Issue Author also receives a separate scoped session. Deterministic Git operations, test execution, status checks, and transitions are attributed to the harness or coordinator. The maximum background Agents setting limits simultaneously executing background sessions; interactive Chat has its independent capacity. Workflow shows the effective allocation, stable agent IDs on stage cards, and distinct used and planned session counts. If policy changes during an active task, new assignments apply to subsequent work through a recorded plan revision. Historical assignments and evidence retain their actual session identities.

The discovery agent analyzes a project's repository, existing issues, changes, engineering guidelines, and available quality evidence. It identifies actionable findings, checks for duplicates, and proposes or creates issues within project policy. Project chat, manual discovery, and owner-configured schedules submit project-scoped discovery runs. Findings appear as chat proposals until authorized publication; resulting native issues enter Issue intake; preparation follows manual selection or the applicable automatic preparation policy. Discovery can propose a linked issue in another repository when explicitly authorized. The detailed engineering role instructions and evaluation criteria will be designed separately.

### Independent code review

Status: lower-priority product draft, confirmed by the maintainer on 2026-12-20. The detailed lifecycle and collaborator-specific automation policy will be refined after the core Task workflow. Independent review within development Tasks remains part of core delivery.

The Reviews view monitors native PRs and MRs submitted by collaborators. Each Review record has a stable local `!` reference and binds to the native proposal, with candidate-specific revision and review-run history. The owner can request a review manually or configure automatic review selection, such as proposals requesting review from the connected account. The dedicated PR/MR Reviewer agent has its own selectable runtime/model profile and shares the repository instructions, evidence harness and structured finding contracts with task review. A review shows the author, target and source branches, candidate revision, reviewer profile, verdict and blocking findings or observations. It uses read-oriented candidate access and never requires a development Task. Review publication and follow-up issue proposals are separate decisions. New commits require reassessment. The review workflow presents candidate and evidence collection, the PR/MR Reviewer run, the review publication decision and native publication; it shares the Task workflow presentation and stage details. A review produces a report and proposed native review or comments, with publication independently governed by project policy. It can suggest a follow-up issue through project or review chat. A review of someone else's change has its own lifecycle and does not require a Task or permission to edit the contributor's branch. Merge authority remains a separate operation.

### Continuous repository quality review

A project may enable a recurring quality audit. The owner can trigger it manually, after a configurable number of newly integrated development tasks, or on a configurable time interval. The proposed defaults for an enabled audit are five integrated tasks or seven days, whichever threshold is reached first. The coordinator records the last audited target revision and counts newly integrated outcomes since that checkpoint. Serialize audits for the same project and coalesce simultaneous triggers. Schedule them within the same agent capacity limit with ordinary task work retaining priority.

First collect deterministic evidence from the target branch, build and test outcomes, architecture or dependency checks, recent integrated changes, prior findings and open issues. An audit agent assesses architecture consistency, alignment with project requirements and principles, recurring defects, maintainability and gaps in verification. Record actionable findings with location, observed evidence, impact and suggested acceptance criteria. Deduplicate against the backlog and earlier audit findings. An audit produces issue proposals in the project conversation. The Issue Author prepares native content; project policy determines whether publication requires approval or runs automatically. The owner may enable automatic assignment of audit-created Issues. Project Settings configures a maximum number of automatically published Issues per audit cycle and a maximum number of outstanding automatically admitted Tasks. Count successfully created native Issues once, using their durable identities, and count incomplete automatically admitted Tasks across the Project. Evaluate these limits deterministically before automatic publication and admission. When either applicable limit is reached, hold further automated creation or admission, preserve proposed findings and Task preparation results, and report the reason and remaining work in project Chat. Existing authorized work can continue, and owner-directed work follows its ordinary authorization. Admit an automatically prepared group of dependent or shared Tasks only within the available capacity and coverage constraints. Recheck the limits before resuming automated intake; preserve deduplication and existing Issue identities. Each correction enters the normal task queue, TDD and integration workflow. The next audit uses a new integration checkpoint and respects limits on repetitive discoveries.

### Activity summaries

Project and group conversations provide a Recent changes action. The user can request a summary of integrated changes, newly created issues, active tasks, blockers and audit findings since a selected time or previous summary. Collect the underlying change, merge, issue, task and verification facts through deterministic queries and retain their references. An agent synthesizes a concise explanation and highlights decisions requiring attention. Projects may enable a recurring digest, with each summary inserted into the corresponding chat and a recorded coverage interval. Automatic operation remains inspectable through this summary and the source task or native artifact links.

## Conversations and human control

- Group chat can inspect the aggregate backlog, discuss priorities, and propose tasks for an explicitly selected project. Project Chat can discuss architecture, active work, maintenance, and incoming Issues. Issue Chat focuses on interpreting the native source, clarifying requirements and revising its Issue Definition. Task Chat focuses on its requirements, workflow, findings and deliverables. Review Chat focuses on the candidate, findings and review outcome. Typed references can be used in conversation to open or discuss the corresponding object.
- Messages retain their scope, author, role, and relevant task or run references. Multiple agent contributions remain separately attributable. Conversation history can be revisited and supplied as relevant context to subsequent task execution.
- Conversational assistance can discuss information, interpret requests, and prepare proposals. Long-running work and repository-changing operations enter the tracked task and authorization flow; a message labeled with an engineering role retains the corresponding provenance, and an active managed agent run is shown when actual task execution begins.
- The user can enter a request and accept a proposed task, revise an existing task, or create a blocking follow-up. A proposal becomes a tracked task or task revision through an authorized application action, with its relationship to the conversation recorded.
- The composer offers compact actions to request an AI-prepared issue draft, discover issues in the current project, or request a follow-up from a task conversation. Created drafts remain identifiable local proposals until authorized native publication. The user reviews and gives feedback on agent-generated issue content.
- The composer supports voice input with a visible recording state and transcription preview. The user can review or correct the transcribed request before sending it to the agent. The speech-to-text integration is an implementation decision and is separate from repository publication authority.
- A blocking follow-up appears as a separate task and prerequisite. The original task shows why it is blocked and resumes only after the required outcome and authorization conditions are satisfied.
- The product surfaces requests for clarification, approvals, failure reasons, progress, and completed outcomes without requiring the user to monitor every tool call. Relevant result details, diagnostics, and native artifact links remain available on demand.
- A status-bar indicator shows the number of unresolved owner decisions across managed workspaces. Its flyout lists the requested operation, workspace, project and task or review when applicable, and opens the associated Chat. The owner approves, rejects or requests a revision through that conversation. Decisions are independently scoped to the corresponding proposal and evidence.

## Repository engineering context

Every registered project uses the same required, conventional engineering documentation paths. DevAgents resolves files through deterministic filesystem operations at the selected Git revision. This avoids spending model capacity on discovering which files constitute the project's engineering contract. The documents are ordinary Markdown and are useful to engineers and other development tooling.

| Required path | Contents |
| --- | --- |
| `docs/product/README.md` | Product intent: purpose, users or library consumers, supported outcomes, scope and long-term direction. |
| `docs/principles/README.md` | Engineering principles and coding conventions. |
| `docs/architecture/README.md` | System boundaries, module responsibilities and material architecture constraints. |
| `docs/development/commits.md` | Commit format, examples and squash conventions. |
| `docs/development/verification.md` | Build, test and review expectations and executable verification commands. |

Repository registration checks these exact paths mechanically. Product intent is mandatory for every Project, including libraries and internal tools. Setup asks for the desired outcomes, consumers, scope and direction and the Agent authors the product intent file. The Planner, Architect, Reviewer and audit roles receive the approved product intent together with the relevant principles and architecture so that local engineering work and long-term improvements remain aligned. If files are missing, software generates their standard templates in a repository setup candidate. An Agent fills them using the repository's existing guidance, code and build configuration and the maintainer's feedback. The maintainer approves the substantive result before it is integrated through the repository's governed Git path. Automatic task development can begin after the required documents are present and approved in the target revision. Existing files are preserved and can be revised by an agent through a proposed change. Root guidance such as `AGENTS.md` and `CONTRIBUTING.md`, and explicitly linked repository documents, can supply additional context.

Engineering guidance is owned by the source repository. Project Settings reports required paths, present or missing status and read-only effective contents. Request document changes through chat; an Agent prepares the change for the maintainer's review. Workspace and native group views aggregate project information. The effective guidance view identifies contributing files and highlights unresolved conflicts. Operational project settings hold local paths, concurrency, task automation and delivery authority.

| Scope | Owner-facing input |
| --- | --- |
| Workspace | Registered repository paths, Project connection references and workspace execution capacity. |
| Group / subgroup | Native namespace identity and aggregated repository context. |
| Project | Repository-owned product intent, principles, architecture, commit guide and verification documents; local operational settings. |
| Task | The authorized description, acceptance criteria, relevant issue context, and task-specific constraints. |

For every run, DevAgents resolves relevant guidance from the selected repository revision and provides it to the executing agent together with the task. Project policy governs delegation and external writes. Conventional engineering documents guide implementation, verification, and review. The selected guidance and repository revision are recorded with execution evidence so a changed rule can trigger appropriate reassessment. Product behavior distinguishes **Soft Guidance** (repository conventions and architecture intent guiding Agent authorship and Reviewer assessment) from **Enforced Guardrails** (mechanically checked boundaries such as protected paths like `build/verify.ps1`, governing principles, or test-integrity rules; violations pause execution and route an explicit decision request to Desktop Chat).

Commit message generation consumes the commit guide; deterministic validation applies to rules that can be expressed mechanically. Every project provides the fixed script entry point `build/verify.ps1`, which the harness invokes using PowerShell. It owns repository-specific build, lint, test and other required checks. Registration checks for the script and creates a template if missing; an Agent implements or adapts it and the owner approves it with the engineering documents. The verification document describes the script and targeted checks for TDD. The script interface, output and evidence requirements are a technical contract for subsequent design. The application captures tool results and independently enforces required evidence at each stage.

## User interfaces

| Surface | Experience |
| --- | --- |
| Project navigation | Compact provider-native group, subgroup, and repository tree. Switch between aggregate group views and individual projects. |
| Group and project chat | Discuss direction, backlog, priorities, findings, or requested work. Distinct agent roles identify their contributions. Published issue proposals become eligible for project-scoped task preparation under the applicable authorization. |
| Project Issues | Browse all Issues by local reference and native metadata, filter by state, open an Issue detail page, select one or more open Issues and use the Prepare & queue / Prepare only split action. See clarification requests and linked Task progress. |
| Issue detail | Open an Issue by its `#` reference. Inspect the Original Issue and its native link, generate or revise the structured Issue Definition, review the analysis history, navigate linked `&` Tasks and discuss requirements in Issue Chat. Prepare Tasks from the current validated definition. |
| Task list | View prepared issue-backed tasks throughout the selected workspace, group or project, status, dependency summaries, and active agent progress. Search by local Task or Issue reference, native Issue reference, task title and relevant text. The Status column header opens a multi-select status filter. Click sortable column titles to change ascending or descending order. A segmented List/Canvas control selects the view. The canvas retains the prerequisites of matching tasks and uses right-button drag to pan and mouse-wheel zoom around the pointer, with fit and reset controls. |
| Reviews | Browse Reviews by their local `!` references and native PR/MR metadata using the same searchable, sortable, status-filtered table pattern as Tasks. Open a review with native branches, candidate revision, state and review action. Workflow, Candidate, Findings and Publication tabs present grouped workflow stages with selectable details, review evidence, verdict, and publication decisions through the conversation. |
| Task detail | Follow clickable namespace and repository breadcrumbs, view the active branch, inspect agent-generated Task Definition and Acceptance Criteria, read the linked issue list, inspect nested dynamic Workflow stages by plan, acceptance tests, TDD slices, findings and delivery, and inspect Delivery evidence. Select a stage for detailed results. Converse with the agents and request follow-up work. |
| Project actions | Discover and audit repository issues through project chat and open project-specific settings from the project's own workspace. The project offers Issues, Tasks, Reviews, Settings and Setup tabs. Issues remain accessible after preparation and expose their linked Tasks and coverage progress. A validated Task appears within Tasks. |
| Engineering settings | Inspect repository-owned guidance files and their effective context. Structured settings configure issue enrollment, workspace and connection identity, automatic assignment, agent limits and allocation, delivery, review, recurring quality audits, automatic Issue publication and outstanding Task limits, digest delivery and capability policy. Changes are applied immediately. |
| MCP and CLI | Access the same project, task, status, result, and authorized control capabilities from compatible tools and automation. |

The main interface keeps optional project navigation, task content, and a persistent resizable conversation close together. A unified window title bar contains a project navigation toggle, the DevAgents logo button opening the main File and View menu, and the workspace, native group, project and current-item path. The workspace name opens a menu of open and recent workspaces. Opening a workspace activates an existing window or creates a separate one. Its right-click menu offers Open, Show in Folder, Copy Path and removal of a recent entry from the list. Removing a recent entry preserves workspace files and task state. Every workspace or group scope lists its immediate child groups and projects above its aggregated Tasks. Selecting a breadcrumb opens the corresponding scope. Selecting a namespace changes the current window scope. Selecting another workspace switches windows. The left navigation pane can be hidden, and the right conversation stays available. Project Settings is a project-scoped tab with immediate setting changes, and application and workspace settings and group overview open separately while preserving the main conversation. Dialogs and flyouts use opaque, readable surfaces. Status icons, provider logos, and tooltips convey state and context compactly. The status bar uses status icons with numeric counts and English tooltips for ready and running work, blockers, review and merge waits, and unsuccessful or canceled work. Counts open the corresponding filtered tasks; the Agent occupancy control distinguishes background and interactive capacity and shows active runs, their Task, review or conversation context, roles and branches, with navigation to the owning work. Project discovery and settings are available within the selected repository's own context. Views emphasize decisions and outcomes. Technical details such as provider-specific agent events, MCP calls, worktree paths, retries, and repository transport requests belong in expandable execution details and diagnostics.

Compact status displays retain accessible names and explanatory tooltips. The status bar always displays every Task status in a stable order, including zero counts, and each count opens its filtered task list. The task list and conversation scroll independently, and new conversation messages scroll into view when the user is following the latest messages. Progress and pending decisions remain meaningful when one task contains many rounds or a group contains many repositories.

## External entry points

The desktop application is the primary human interface. A local MCP interface enables tools such as Codex to discover projects, list and submit tasks, inspect dependencies and status, obtain results, and make permitted task-control requests. The CLI provides corresponding scriptable operations. Each entry point uses the same project identities, task records, authority and state. Long-running submissions return an identifiable task that callers can query later. External MCP and CLI clients may submit and control Tasks within the applicable authority and request repository operations or changes of intent. A decision requiring approval by the maintainer is always presented in its owning Desktop Chat, regardless of which entry point originated the proposal. External Agent messages and client requests cannot satisfy that human decision. Return the pending decision identity and actionable state to the caller. Automatic Project capabilities continue under their configured policy and current evidence.

## Authorization and user-visible outcomes

Agents operate within the project owner's configured authorization. The owner can configure issue triage and comments, discovery, issue creation, implementation, candidate publication, or further delivery actions independently. The task can retain the project default, request a narrower policy, or record the owner's scoped integration approval within project capability restrictions. The UI shows pending decisions, active work, blocked dependencies, failures, and review-ready results. It should make the source of each automated action and its resulting repository artifact clear.

### Delegation policy

The maintainer confirmed the default delegation model on 2026-12-18: assigned agents may complete development, TDD, review and draft PR/MR delivery autonomously. Publishing issues or comments and merging PRs/MRs require the owner's approval by default. Each project has a capability policy with three modes: Disabled, Ask for approval, and Automatic within policy. Queuing the task assigns work to an available agent. Each subsequent operation must satisfy its capability mode, current task intent, project limits and the transition's evidence requirements. An approval is scoped to the indicated task, capability and intended action. A discovery agent's own issue creation or an external label change cannot expand its authority. The user may pause or cancel assigned work, and pending decisions and their consequences appear on the relevant task. Application-level or Project-level suspension is an effective execution and publication gate independent of the capability modes configured for that Project.

| Capability | Confirmed default mode |
| --- | --- |
| Read repository and analyze issues | Automatic after explicit project registration and a scoped analysis request. |
| Scheduled discovery | Disabled until the owner enables a schedule. Findings can remain local proposals. |
| Publish or update issues, publish comments | Ask for approval; the owner can opt into bounded automatic publication. |
| Implement, test, and review in isolated worktrees | Automatic for queued tasks within the agreed scope. |
| Create or update a draft PR/MR | Automatic for an assigned task with recorded candidate evidence and visible outstanding required checks. |
| Direct target-branch commit, merge PR/MR and close native issues | Ask for approval by default. The owner may explicitly enable automatic integration per project or task, subject to provider protection and completion requirements. |

Project capabilities are configured once in Project Settings. Task assignment is controlled through its lifecycle and contextual task actions. The UI explains the applicable rule and links to the project policy. An explicit approval is issued by the maintainer through the owning Desktop conversation and is bound to the precise operation intent, destination, payload or reviewed candidate, and governing revision. A material change invalidates the approval and requests a new decision. For Automatic capabilities, the coordinator evaluates the current policy and evidence before performing the changed operation. Material scope changes return for an owner decision; ordinary stage transitions continue without repeated approvals when the policy allows them. The UI exposes stale and withdrawn decisions and their current replacements. To minimize approval fatigue, Desktop Chat approval cards separate **Verified by Harness** facts (such as isolated worktree execution, passing required checks, untouched protected boundaries, absence of credential leakage, and current target revision) from **Needs Owner Judgment** decisions (such as product intent, scope or contract changes, and external publication or integration), following [ADR-002](../adr/ADR-002-agent-behavior-constraints.md).

Repository credentials are configured by the user and remain under host control. The application grants the agent the task-specific context and tools it needs. Local code changes are isolated, and repository mutation follows the policy of the owning repository. An authenticated supported subscription runtime and the repository's required engineering tools are execution prerequisites. Passenger is required for supported semantic engineering workflows. If a repository, runtime, credential or policy becomes unavailable, the affected operation reports the condition and recoverable state.

The complete product is successful when a maintainer can guide several independent repositories from one workspace, understand the backlog and its dependency graph, delegate queued tasks, and receive verifiable repository outcomes. It should resume recoverable tasks without duplicate issues or candidates, and record a human intervention in a form that changes subsequent agent behavior.

## Product acceptance scenarios

| Scenario | Observable result |
| --- | --- |
| Create and initialize a repository | A new provider-native repository appears under the chosen namespace; the local project enters guided Setup and normal dispatch waits for approved initial content. |
| Register GitHub and a self-managed GitLab repository | Each project appears in its native namespace, including nested GitLab subgroups, and has independent settings. |
| Open a namespace with several projects | The aggregate task list and status counts include descendant projects; selecting a task opens its owning project context. |
| Receive, analyze and queue an Issue | The Issue has a stable local reference and native link. Its detail page retains source content, a structured Issue Definition revision, clarification and history. Task preparation links usable acceptance criteria to that exact definition revision. Native comments and task assignment remain independently controllable. |
| Prepare several related and unrelated Issues | The Planner consumes the current validated Issue Definition revisions and forms suitable independent Tasks, including one-to-many and many-to-one mappings, with acceptance coverage, clear prerequisites and preserved native identities. Prepare only retains validated Tasks in Backlog. Prepare & queue admits them for execution. |
| Revise an Issue Definition after planning | The latest definition and reason for revision appear in the Issue detail page. Previous revisions remain linked to prior Task revisions, affected work is reconciled, and unresolved requirements block their dependent proposals. |
| Reference Project objects | Each Project starts separate ID sequences for Issue `#1`, Task `&1` and Review `!1`. References stay fixed through reloads, retries, native renames and new revisions, and identify the correct object across Project-scoped lists, details, Chat and links. Aggregate views qualify the Project. Native numbers remain distinguishable from local numbers. |
| Draft scenario: review a collaborator's candidate | A searchable review list and workflow details expose candidate identity, findings, verdict and publication state; review publication respects its own policy. |
| Add a dependency and create a cross-repository follow-up | The dependent task shows its blocker, and the destination repository receives or reuses a linked issue under explicit authority. |
| Prepare a Task for a release branch and later change its target | The original and new target revisions remain traceable, obsolete delivery evidence is invalidated, and the final Task completes only after verified integration into its current authorized target. |
| Target branch has existing unrelated failing checks | Baseline and candidate results remain distinct. Draft work can proceed; integration waits for passing required checks or a verified, previously approved baseline exception. |
| Submit a development task with a required review | The task yields a verifiable candidate, and the workflow exposes actual stage outcomes and its native candidate reference. |
| Review requests changes | A later implementation iteration addresses the findings; prior candidate, review and verification histories remain inspectable. |
| New evidence requires a major change outside the approved Task scope | The Agent proposes the revised objective, architecture or engineering rules in Chat; execution resumes against the authorized revision, while routine in-scope decisions proceed autonomously. |
| Owner changes criteria or creates a blocking follow-up during execution | The change is recorded, stale delivery evidence is identified, and the affected task pauses or re-evaluates readiness. |
| Cancel a Task with an unmerged generated PR/MR | The Task stops, its own proposal is closed under the cancel authority, recoverable commits and evidence are retained, and the worktree is cleaned up only after recovery content is secured. |
| Interrupt a run or restart during remote publication | The task can reconcile its execution state and repository artifacts before retrying, avoiding duplicate issues, branches or PR/MRs. |
| Request project discovery | Findings include repository evidence and duplicate checks, and published issues enter intake under project policy. |
| Reach a Project's automatic audit work limit | Further automatic Issue publication or Task admission waits, pending findings remain visible in Chat, and existing authorized work can continue. |
| Configure guidance and use multiple entry points | Workspace, group, project and task context are visible, and the UI, CLI and MCP see the same task and authorization decisions. A human-required decision originating through an external tool remains pending until the owner approves it in Desktop Chat. |
| Register an existing repository with missing engineering files | Software locates required files and creates templates in a setup candidate; an Agent prepares the product intent, substantive engineering documents and verification script for approval. |
| Request Chat while automatic development is active | Interactive Agent requests use their separate configured capacity even when all background Agent slots are occupied. Subscription availability applies to both pools. |
| Prioritize dependent work | Ready tasks are dispatched by effective priority and queue order. A required local prerequisite inherits the dependent task's higher priority, and scope limits remain enforced. |
| Pause automation at application or Project scope | New automated execution and external writes are held in the effective scope; active runs settle safely, while synchronization and Chat continue. Resume makes eligible work available again and retains explicit Task pauses. |
| Close a workspace window and switch workspaces | Managed tasks and periodic checks continue in the tray-resident process, and global capacity is shared across workspaces. Explicit exit settles work for recovery. |
| Choose different runtimes for development and review | Selected runs retain provider identity and independent quota observations; unavailable subscription usage suspends that runtime's dispatch. |
| Change a previously approved issue payload or delivery candidate | The original approval becomes stale, the current proposal is visible, and policy is evaluated against its new evidence before publication. |

## Product review outcome

The maintainer confirmed the independent Issue detail, persistent Issue Definition and `#`, `&`, `!` Project object reference design on 2026-12-21. On 2026-12-20 the maintainer confirmed the core product behavior, including automation suspension, deterministic priority-based scheduling, independent interactive capacity, Agent decision boundaries, integration evidence, cancellation and recovery, explicit Task target branches, Desktop-only human approvals, repository-owned product intent, and bounded automatic discovery and intake. Earlier decisions and the revised prototype define the remaining confirmed core product interactions. Standalone collaborator Reviews remains a lower-priority product draft. Release sequencing and detailed implementation contracts are to be refined during formal delivery planning.

## Deferred implementation details

The product review confirmed tray residency, single active repository ownership and local history, global and scoped capacity limits, default independent review, required repository documents and verification script, material issue-change reconciliation, bounded recovery, automatic scoped conflict resolution, centralized pending decisions, destination-scoped issue publishing, evidence-based external prerequisites, subscription runtime selection by application, project and Agent role, default Issue intake by the connected account assignee, and revision-bound approvals. The maintainer confirmed one open window per workspace, project-level Issues/Tasks/Reviews/Settings tabs, and independent structured Task Definition preparation. The maintainer also confirmed the December 20 product review outcome above. The questions below are implementation design topics to refine incrementally during development.

| Decision | Why it matters | Direction to evaluate |
| --- | --- | --- |
| Conversation authority and approval lifecycle | Approval is revision-bound and a material change invalidates it. | Define the durable proposal identity, rejection, withdrawal, expiry and concurrent revision handling. |
| Engineering guidance, role Skills and script contracts | Fixed paths and a fixed verification entry point are confirmed. Detailed instruction precedence, role inputs and structured check evidence determine repeatable automation. | Specify deterministic file precedence, explicit conflicts, role contracts and script modes for targeted TDD versus full acceptance checks. |
| Cancellation, recovery and local history | Interrupted work, exhausted retry budgets, canceled native proposals and ownership transfers require recoverable outcomes. | Define recoverable shutdown, cleanup authorization, default retry budgets and retention of local history and checkpoints. |
| Repository synchronization and onboarding | Enrollment by connected account, approval-based material reconciliation and automatic guidance setup are confirmed. | Specify initial import, periodic issue/PR synchronization and rate-limit backoff, stable ownership claims, and observability of connection failures. |
| Runtime capability and isolation | All three integrations must meet subscription and harness requirements without unexpected billing or unauthorized tool access. | Verify supported versions and safe execution for each adapter, including usage observation, scoped credentials, cancellation, and Passenger MCP access. |
| Release sequencing | The complete product design defines the intended outcome. | Scope and plan implementation after the owner approves the design direction. |

The desktop prototype exercises these product concepts using illustrative information and local presentation interactions. It is a design review aid and makes no repository or agent calls.
