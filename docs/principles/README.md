# DevAgents engineering principles

Status: maintainer-confirmed product and engineering direction, 2026-12-18.

## Desktop visual and interaction language

Use the shared light and dark theme resources in `src/DevAgents.Desktop/App.axaml` and the reusable controls and selectors in `Styles/WorkspaceShellStyles.axaml` for consistent presentation.

- Neutral surfaces and dividers organize content. Hover uses the shared subtle hover surface. Selected navigation uses the shared subdued accent surface, readable foreground and narrow accent indicator. Strong accent fills are reserved for primary actions.
- Danger colors identify destructive operations and cancellation actions. Consequential irreversible actions use the shared confirmation dialog. Status colors communicate success, warning and failure. Native issue labels and types retain their provider colors with readable text.
- Enabled buttons, menu choices, selectable items and navigation targets expose a hand cursor and visible hover feedback. Disabled actions use the ordinary cursor. Text input retains the text cursor, resize handles retain resize cursors, and informational text remains passive.
- Use recognizable icons for desktop actions, with localized tooltips and accessible names. Reserve persistent text for names, content, required input and status. Use descriptive tooltips for information omitted or actually truncated by the visible control. Show the full project name and description when needed, and keep local checkout paths out of project tooltips. Settings titles expose their descriptions in tooltips. Project messages use one severity-ordered diagnostics pop-up beside the title, with Error, Warning and Info levels. Click targets, keyboard activation and focus cues should remain available throughout the interface.

## Responsive desktop presentation

Navigation and selection must respond immediately. Publish the selected scope before loading its content and coalesce presentation work from rapid consecutive selections. Load the folder and repository tree before starting repository content synchronization. Run filesystem access, provider requests, parsing, indexing and expensive projections on background workers with bounded concurrency. The dispatcher publishes presentation state and handles input. Cancel or discard stale results when the active scope changes. Keep observable collections and their item identities stable, apply incremental additions, removals and moves, and batch large content updates. Avoid rebuilding the navigation tree, resetting selection, decoding unchanged images or issuing repeated property notifications for routine background updates. The interface must remain fluid while data is loading. Reusable choice-based actions mark the selected option with a checkmark, maintain one selected value, and execute the selected action only through the main button.

Each Project has one long-lived view model and stable observable collections, retained across refreshes and changes to the navigation hierarchy. Mutate existing state and notify only changed presentation properties. An authority change invalidates cached content without replacing its view model. A switch binds the selected Project's cached content immediately, and a read or projection belonging to another Project may update only its owning state and authority generation. Navigation requests received during Workspace opening select the latest cached destination without waiting for discovery. Repository operations require the corresponding authoritative Workspace and Project. Single-choice menus consistently mark the selected value with a checkmark. An inherited setting displays its parent value in a disabled editor, with a compact linked or unlinked chain icon immediately outside the editor. Show account availability with a green or red status dot on the Connection avatar and display actionable authentication failures.

## Deterministic software first

Use ordinary software for operations that have defined inputs, rules and verifiable effects. Repository synchronization, native identity mapping, queue management, dependencies, authorization, Git operations, commit validation, test execution and evidence collection belong to deterministic application services. Reserve AI for engineering judgment, investigation, design, implementation and review where semantic reasoning adds value.

Resolve required project documents from fixed, conventional repository paths through ordinary file operations. Generate standard templates mechanically when required files are missing. The agent authors the substantive content of those documents and the repository's verification script. Once established, the application invokes the fixed `build/verify.ps1` entry point and records its actual results deterministically. It must not ask a model to discover, choose, interpret, or simulate routine commands. A task can add a required test or improve the script through the normal agent-authored, reviewed Git workflow.

## Explicit configuration and tool discovery

Prefer deterministic operating-system discovery for installed software and explicit application settings or documented configuration files for options. Keep machine-specific and workspace view preferences in local application settings and repository configuration in its designated files. Use suitable secure host storage for credentials. Minimize dependence on environment variables, whose availability can vary across shells, IDEs, desktop launchers, and child processes. Normal desktop operation should work without manually setting environment variables. Use process-scoped environment variables only when required by an external tool's interface or for documented compatibility with existing integrations.

Keep renewable OAuth access and refresh tokens together in secure host storage. Renew an expiring or rejected access token automatically when its refresh authorization remains valid, coordinate renewal across Workspace reads, and request interactive reconnection when the provider rejects renewal.

## Human direction and agent authorship

The maintainer expresses intent, offers feedback, chooses settings and approves decisions. Agents independently make engineering decisions within authorized Task scope and approved repository rules, including explicitly pre-authorized change categories. Material changes beyond these boundaries require an owner decision and an updated governing revision. DevAgents delegates authorship of source code, tests, comments, engineering documentation, issue descriptions and review content to agents. When a deliverable requires human-like drafting, the agent prepares it from the maintainer's direction and project evidence. Repository content changes use the normal controlled Git and publication path.

## Govern AI through a harness

Every AI execution has an explicit task, project, review, setup or conversation scope and role, explicit inputs, controlled workspace and tool access, bounded time and concurrency, structured expected outputs, and an observable result. The application harness evaluates outputs against the relevant contract, actual Git state and independent tool evidence. A run may request an action. The coordinator determines whether the action is authorized and advances the workflow only when its deterministic conditions are satisfied. Keep evidence and recovery information for failed, interrupted and repeated work.

Execute agents through a supported official runtime using the maintainer's subscription. Observe availability and usage through its documented telemetry without spending model capacity on operational queries. Never switch to API-key billing automatically. Treat the selected runtime as execution provenance and retain provider-neutral engineering and evidence contracts.

Behavioral constraints follow [ADR-002](../adr/ADR-002-agent-behavior-constraints.md): every stage declares explicit preconditions (`Requires`), default-deny monotonically attenuated effects (`AllowedEffects`), independent post-stage evidence and untouched frame boundaries (`Ensures` and `Frame`), and continuous runtime invariants (`Always`). Distinguish repository-owned **soft engineering guidance** from harness-enforced **hard guardrails**, and enforce **no evidence, no transition** through Application-owned permits and receipts.

## Repository-owned engineering context

Git repositories and provider-native issues and pull or merge requests are authoritative engineering artifacts. Each Project owns its local coordination state, execution records and isolated task worktrees under its Git checkout's ignored `.devagents/` directory. Workspace views discover and aggregate independent repository checkouts automatically. Linked worktrees resolve to their owning project. Keep product intent in `docs/product/README.md` and engineering guidance in the owning Git repository. Product intent identifies the desired user or consumer outcomes and scope and guides planning, design, review, and long-term quality audits. Keep host secrets in the credential store and reusable connections and workspace preferences at application scope. Favor existing repository documentation and ordinary development tools. Derived indexes can be rebuilt from their sources.

DevAgents developers use C#/.NET and Passenger. Preserve cross-platform product behavior across Windows, macOS and Linux by isolating operating-system-specific integrations. Managed projects may use any language or framework. Each repository documents its own technology and design requirements in the standard engineering documentation paths and exposes a deterministic verification script. Setup guides the owner through the missing decisions and delegates file authorship to an agent.

## Native AOT readiness

DevAgents targets Native AOT readiness across its supported platforms. Prefer source-generated dependency injection, serialization metadata, compiled bindings and statically analyzable code paths. Avoid runtime code generation and reflection-dependent discovery where a deterministic typed alternative exists. Evaluate AOT and trimming compatibility when introducing dependencies. Resolve or explicitly track required compatibility adaptations at their owning integration boundary.

Prove Native AOT readiness with a successful publish and executable smoke verification for the supported release targets. Retain the ordinary managed Release build and test suite as separate regression evidence.

## Independent projects and isolated task candidates

One project represents one Git repository. Cross-project collaboration uses provider-native issues and dependencies. Each executing Task owns an isolated Git worktree; writable development Tasks use their own candidate branches. Commit meaningful stage changes separately, retain evidence for each stage, and squash the final verified change into one delivery commit. Complete development Tasks and remove their worktrees after integration into the intended target branch is confirmed; other Tasks complete and clean up after their required result is verified. Monitor outstanding merge proposals using deterministic provider API polling.

## Observable, test-driven delivery

Use TDD for behavioral changes. Define the overall acceptance proof, then deliver the task in one or more planned vertical slices with applicable unit or integration Red tests, Green implementation and refactoring. Each engineering stage runs its applicable checks through the harness, which records and validates objective evidence. Verify the exact integration candidate against the acceptance criteria. Distinguish pre-existing baseline failures from candidate regressions. Draft work may preserve incomplete verification; integration requires all applicable checks to pass or an explicitly approved baseline exception to be satisfied, with no introduced or worsened failures. Default to an independent Reviewer; project policy may permit the implementing agent to review its own work. Preserve the provenance of test and review results across slices and rework. Let the workflow adapt to evidence, record a new plan when warranted, and route independent findings to separate issues. A project or task may choose direct commit or PR/MR delivery, subject to owner authority, provider protection and current evidence. Bound background and interactive Agent capacity through separate application limits and shared subscription capacity so interaction and background execution remain predictable. Deterministic harness evidence (`Verified`) and AI semantic judgment (`Assessed`) remain explicitly distinct in records and UI so an agent's self-report never substitutes for independent verification.

## Simple product interactions

Expose task assignment, progress, dependencies, results and actionable decisions in a coherent lifecycle. Keep the desktop presentation thin and use the same application commands and queries for desktop, CLI and MCP. Prefer concise guidance, accessible status indicators and progressive detail.
