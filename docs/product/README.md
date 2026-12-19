# Product intent

Status: approved product direction, refined in the product planning conversation on 2026-12-18.

TedToolkit.DevAgents is an AI-powered software development and repository management workspace. It helps developers and maintainers organize repository issues, coordinate dependent work, assign tasks to agents, and intervene when engineering judgment is required.

The primary consumers are individual developers and maintainers of one or more independent repositories on GitHub or GitLab, including a self-managed GitLab instance. They can delegate development and maintenance under their established engineering rules using their own supported Codex, Claude Code or Antigravity subscription.

The product offers a conversational workspace, issue-backed task management, explicit task dependencies, automated engineering work, and reviewable delivery. Provider-native groups and subgroups organize independent projects for aggregate management. Each project represents exactly one Git repository, and cross-repository collaboration occurs through repository issues. Agents use a configured official subscription-backed runtime, with no model API-key billing integration. Passenger provides semantic engineering tooling for C# workspaces. Users guide and approve work through conversation; agents author engineering content and software executes deterministic operations.

Published task requirements and native issue status are authoritative in GitHub or GitLab. Each task has one issue enrolled through project rules. DevAgents owns task status, dependencies, orchestration and agent history. Independent collaborator PR/MR reviews use separate native delivery identities. Development follows test-driven development (TDD). The confirmed default delegation policy permits autonomous development, review and draft PR/MR delivery. Issue or comment publication and merging require approval by default. A development task completes after confirmed integration into the target branch. Outstanding merges are monitored through provider API polling by default every 30 seconds. Periodic quality audits and activity digests support long-term repository maintenance.

The product succeeds when maintainers can understand what needs attention, see which work is ready or blocked, guide agents through conversations and tasks, and receive verifiable results with minimal manual coordination. Human owners determine project direction and delegation rules.

See the [product design](design.md) for the complete product requirements draft based on the confirmed prototype direction, including user journeys, task and agent behavior, acceptance scenarios, and outstanding product decisions. Release scope will be planned separately after product review.
