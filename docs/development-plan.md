# V0.1 development plan

Status: paused pending formal delivery planning. The core [product design](product/design.md) and corresponding [architecture proposal](architecture/project-task-orchestration.md) were refined through the maintainer's product review on 2026-12-20. The milestones below record the prior bootstrap direction. Release scope and sequencing will be reconsidered during delivery planning. The maintainer confirmed on 2026-12-20 that standalone collaborator PR/MR Reviews is lower priority and remains a draft for refinement after the core Task and independent task-review workflow.

The first release will discover one evidence-backed repository issue, create it once, implement the authorized change in isolation, create a draft PR or MR, obtain independent review and CI proof, and place the final candidate before the owner for merge.

| Milestone | Outcome | Verification |
| --- | --- | --- |
| 1. Foundation and Codex connection | Shared .NET 11 build conventions, Avalonia/SukiUI desktop, generated DI, SDK-based subscription authentication, Passenger MCP, read-only Agent task | Release build, desktop rendering, protocol connection and one real read-only task |
| 2. Self-created issue | Inspect a workspace, list and create GitHub or self-managed GitLab issues, and reuse matching issues | DevAgents creates its own follow-up issue and reuses it on retry |
| 3. Issue-to-draft delivery | Load an authorized issue, create a branch and isolated Git worktree, dispatch a writable Codex turn, verify, commit, push, and open a draft PR/MR | DevAgents implements a small issue in its own repository and produces a draft candidate |
| 4. Review and verification | Independent review, CI status, bounded rework, and an owner merge decision | Candidate-bound delivery and verification on both platforms |
| 5. Durable execution | Persisted file-based scheduling and run state, recovery, cancellation, and quota handling | Restart, duplicate dispatch, stale candidate, and interruption tests |
| 6. Proactive maintenance | Evidence-backed repository audit, authorized issue creation, and automatic dispatch | DevAgents discovers and delivers its own maintenance task without repeated issue or PR creation |

Initial work establishes the application and first vertical slice. The subsequent milestones introduce external repository mutations and autonomous scheduling only through explicitly configured project authority.

The bootstrap verified ChatGPT subscription authentication and installed Passenger IDE integration. A read-only turn returned the first heading of the product document and the App Server emitted a completed `passenger/editor_text` MCP tool call. Repository issue creation and retry deduplication were subsequently exercised against the DevAgents repository. The desktop prototype and seven existing automated tests have been verified during product design. The implementation order remains pending review.

Each new delivery is scoped and verified using the TedToolkit project-development workflow. The original bootstrap targeted Codex subscription authentication. The revised complete-product design includes subscription-backed Codex, Claude Code and Antigravity runtimes, a runtime-neutral orchestration contract and quota reporting. The order of runtime integration, management capabilities and automatic delivery will be established in the post-review release plan.

## Self-development workflow

- Capture each independently deliverable change in a repository issue, starting with [issue #1](https://github.com/TedToolkit/DevAgents/issues/1).
- Develop from `development` using an issue-specific branch. Use a Git worktree for agent-dispatched development so concurrent tasks have isolated checkouts.
- Verify the candidate locally, open a draft pull or merge request linked to the issue, and use CI and independent review before owner-directed merge.
- Once issue creation is available, use DevAgents to plan the next issue. Once draft delivery is available, use DevAgents to implement an authorized small issue in its own repository.
