# V0.1 development plan

The first release will discover one evidence-backed repository issue, create it once, implement the authorized change in isolation, create a draft PR or MR, obtain independent review and CI proof, and place the final candidate before the owner for merge.

| Milestone | Outcome | Verification |
| --- | --- | --- |
| 1. Foundation and Codex connection | Shared .NET 11 build conventions, Avalonia/SukiUI desktop, generated DI, SDK-based subscription authentication, Passenger MCP, read-only Agent task | Release build, desktop rendering, protocol connection and one real read-only task |
| 2. Repository adapters | GitHub and self-managed GitLab issue, PR/MR, review, and CI operations | Contract tests and integration tests on disposable repositories |
| 3. Durable execution | Git workspace isolation, scheduling, SQLite recovery, cancellation, quota handling | Restart, duplicate dispatch, stale candidate, and interruption tests |
| 4. Delivery workflow | Approved Issue to draft PR/MR, independent review, verification, and bounded rework | Candidate-bound end-to-end delivery on both platforms |
| 5. Proactive maintenance | Evidence-backed repository audit, deduplication, authorized Issue creation, and automatic dispatch | Real defect discovery and one delivery cycle without repeated Issue or PR creation |
| 6. Self-hosted development | Use DevAgents to coordinate its own repository maintenance tasks | Owner observes an independently verified development candidate in DevAgents' own repository |

Initial work establishes the application and first vertical slice. The subsequent milestones introduce external repository mutations and autonomous scheduling only through explicitly configured project authority.

The SDK-based adapter has verified ChatGPT subscription authentication and an installed Passenger IDE. A read-only turn returned the exact first heading of this repository's product document and the App Server emitted a completed `passenger/editor_text` MCP tool call. This establishes the first self-development tool integration using the new application. The consolidated Desktop solution builds in Release with zero warnings and errors, all four deterministic tests pass, and the SukiUI desktop window starts successfully.

Each new delivery is scoped and verified using the TedToolkit project-development workflow. The first release uses Codex subscription authentication. Additional Agent runtimes, a richer management UI, and automatic merges under explicit repository policy are subsequent expansions.
