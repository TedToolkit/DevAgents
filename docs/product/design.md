# DevAgents product design

Status: Draft for product review, 2026-12-18.

## Product experience

DevAgents is a repository-centric workspace for organizing and delegating software engineering work. A maintainer can organize independent projects into groups, guide their direction through conversation, manage issue backlogs and dependencies, and inspect or intervene in active work. The desired result is a predictable engineering process that increasingly handles routine maintenance and implementation autonomously.

The initial target audience is developers and maintainers using GitHub or GitLab, including self-managed instances. Projects use the maintainer's own Codex subscription and installed Passenger tooling. All requirements below describe the intended complete product; release sequencing is a separate decision.

## Domain relationships

```mermaid
erDiagram
    GROUP ||--o{ PROJECT : organizes
    PROJECT ||--o{ TASK : owns
    TASK ||--o{ TASK_DEPENDENCY : requires
    TASK ||--o{ RUN : produces
    AGENT ||--o{ RUN : executes
    RUN ||--o{ EVIDENCE : records
    TASK ||--o{ DELIVERABLE : produces
```

| Concept | Meaning |
| --- | --- |
| Group | A native repository namespace for aggregated task views, status, and management conversation. GitHub namespaces correspond to repository owners, and GitLab group hierarchies include subgroups. |
| Project | One Git repository, its workspace, remote connection, engineering rules, and delegation policy. |
| Task | An issue-backed unit of work with an objective, acceptance criteria, dependencies, eligibility, status, and conversation. |
| Task dependency | A prerequisite task in the same project, or a tracked external repository issue. Its outcome can unblock dependent work. |
| Agent | A reusable engineering role and capability configuration. Agents are assigned when a task executes. |
| Run | A particular agent execution attempt with its workspace, events, state, and evidence. A task can have multiple runs. |
| Deliverable | An investigation report, issue comment, issue, PR/MR, or other outcome required by a task. |

## Projects and repository boundaries

- A project represents exactly one Git repository. The user can open and operate several projects concurrently.
- The navigation tree mirrors the repository provider's namespace hierarchy. [GitHub organizations and personal accounts](https://docs.github.com/en/get-started/learning-about-github/types-of-github-accounts) own repositories. [GitLab groups and subgroups](https://docs.gitlab.com/user/group/subgroups/) can contain projects and nested subgroups. Group views aggregate tasks recursively across descendant repositories while preserving repository ownership and individual project policy. Source server and native namespace identity distinguish groups from different provider instances. The user selects a project for repository-specific settings and operations. Group conversations can discuss priorities across member projects and propose project-scoped tasks.
- Projects have independent task graphs, execution policies, workspaces, and repository credentials. Cross-repository work creates an issue in the destination repository and links it as an external dependency when required. A task never edits another project's checkout directly.
- The repository connection supports GitHub and custom GitLab instances, including their native issue and PR/MR identities. The user can register a local checkout or select a remote repository to obtain a local workspace.
- A project settings view presents repository and branch configuration, engineering context, issue eligibility, agent permissions, automatic discovery, and execution limits. Normal onboarding discovers suitable defaults and allows explicit correction.

## Task and issue management

### Source and ownership

Tasks represent repository issues in the normal workflow. DevAgents synchronizes existing issues, accepts new work from project conversation or manual entry, and can create issues for accepted work. Triage and investigation can begin against an existing issue before implementation is authorized. A stable mapping between the project, issue identity, and task prevents duplicate work.

A user can view and filter all tasks, inspect their dependencies, edit the description and explicit acceptance criteria, and create related tasks from a conversation or review finding. Newly received native repository issues appear in the corresponding project backlog, where the user can request analysis, prepare a proposed comment and decide whether the task is eligible for implementation. The project itself provides discovery, triage, and settings interactions.

### Status and eligibility

Execution eligibility is independent of status. A project owner defines which issues agents can process, using explicit approval, issue labels, source, task category, or a project-wide policy. The eligibility decision is visible on each task. A task becomes runnable only when its required inputs, authorization, and prerequisites are satisfied.

| State | User meaning |
| --- | --- |
| Backlog | Issue or task exists and awaits preparation or an owner decision. |
| Blocked | A prerequisite, clarification, or external condition is outstanding. |
| Ready | The task is eligible and its prerequisites are satisfied. |
| Running | An agent is handling a stage of the task. |
| Review | A candidate or result awaits verification or an owner decision. |
| Completed | The required deliverable and the configured completion conditions are satisfied. |
| Failed / Canceled | An unsuccessful or stopped attempt is visible with recovery options. |

Dependencies form an acyclic graph within each project. The UI exposes what a task depends on, which tasks it blocks, and the reason it cannot proceed. Cyclic relationships are rejected with an explanation. External issue links carry their own status and can block a task when the owner requires it.

### Human intervention

Every task has a dedicated conversation. The user can clarify acceptance criteria, request a change, challenge a decision, or create a follow-up task. A new actionable finding becomes a visible task or a revision of the current task's requirements, with its relationship and execution impact recorded. An agent receives the current authorized task and relevant conversation context at the next appropriate execution boundary. The UI shows when a clarification requires the current attempt to pause and when a dependent task has become eligible.

Task detail provides Description, Acceptance Criteria, Workflow, and Delivery views. Task history preserves revisions to the description and acceptance criteria, state changes, agent activity, findings, and linked results. The workflow diagram shows actual execution stages, the responsible agent, attempt or revision, state, and one-sentence outcome of each stage. Implementation, verification, and review can repeat when a review requests changes. A new candidate revision creates a subsequent iteration while earlier reports and findings remain visible and tied to their own candidate. Select a stage to inspect its complete result, including review findings, verification details, and their resolution. The current review outcome governs delivery readiness. Candidate links, changed files, and PR/MR evidence are available in delivery details.

## Agents and discovery

Agents execute tasks, including discovery tasks. Their roles describe capabilities that are assigned at execution time. Engineering roles include planning, implementation, review, and discovery. A task workflow selects the appropriate roles and starts runs when needed. The owner can observe active runs and intervene through their task context. Project chat can interpret a maintainer's request and propose work for that backlog.

The discovery agent analyzes a project's repository, existing issues, changes, engineering guidelines, and available quality evidence. It identifies actionable findings, checks for duplicates, and proposes or creates issues within project policy. Project chat, manual discovery, and owner-configured schedules submit discovery tasks. These investigation tasks may be local until an actionable repository issue is established. Findings enter the same task backlog and eligibility process as issues from a human. Discovery can create a linked issue in another repository when explicitly authorized. The detailed engineering role instructions and evaluation criteria will be designed separately.

## Repository engineering context

Projects can use ordinary repository documentation as engineering context. The owner selects or reviews the paths, scope, and precedence of the rules. DevAgents can discover conventional files including `AGENTS.md`, `README.md`, `CONTRIBUTING.md`, architecture decisions and principles under `docs/`, build instructions, code conventions, and existing project Skills. Teams can keep their existing documentation structure and explicitly configure additional paths. A detected file list and a short context preview make the active sources understandable to the owner.

Engineering guidance has explicit settings scopes. Workspace rules express common architecture, coding, and verification expectations. Native groups and nested GitLab subgroups can supply shared guidance to descendants. Individual project settings supplement these defaults with repository-specific requirements and selected documentation. The effective guidance view identifies every contributing scope and highlights conflicts that require the owner to resolve. The inheritance rules concern engineering context only and preserve independent repository authorization and task ownership.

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

The main interface keeps compact project navigation, a scrollable task list, and a resizable conversation close together. Opening a group or project scopes the task view and its conversation. Opening a task scopes the conversation to that task and exposes its description, acceptance criteria, and iterative workflow. Status icons, provider logos, and tooltips convey state and context compactly while retaining accessible labels. The status bar summarizes the active scope, ready and running work, blockers, and review-ready results. Project discovery and settings are available within the selected repository's own context. Views emphasize decisions and outcomes. Technical details such as Codex turns, MCP calls, worktree paths, retries, and repository transport requests belong in expandable execution details and diagnostics.

## Authorization and user-visible outcomes

Agents operate within the project owner's configured authorization. The owner can allow issue triage and comments, discovery, issue creation, authorized implementation, candidate publication, or further delivery actions independently. Task-specific grants can narrow the project policy. The UI shows pending decisions, active work, blocked dependencies, failures, and review-ready results. It should make the source of each automated action and its resulting repository artifact clear.

The complete product is successful when a maintainer can guide several independent repositories from one workspace, understand the backlog and its dependency graph, delegate eligible tasks, and receive verifiable repository outcomes. It should resume recoverable tasks without duplicate issues or candidates, and record a human intervention in a form that changes subsequent agent behavior.

## Open design questions

- Which default issue labels and approval rules are most useful across GitHub and GitLab projects? The prototype uses `agent-ready` as an illustrative label.
- How much task state should be synchronized to native repository labels or project boards versus maintained as local scheduling state?
- Which delivery actions may execute automatically under a project policy, and which should require an explicit owner decision?
- How should project conversations, task conversations, and human follow-ups be summarized across multiple execution attempts?
- What background execution lifecycle is expected when the desktop window is closed?

The desktop prototype exercises these product concepts using illustrative information and local presentation interactions. It is a design review aid and makes no repository or agent calls.
