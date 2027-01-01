# Add status bar Agent activity broadcast feed and restart reconciliation

- Source: [DevAgents Issue #64](https://github.com/TedToolkit/DevAgents/issues/64)
- Baseline: `development`

## Goal

Add a deterministic, cross-project **Agent Activity Broadcast Feed** in the middle-left of the Desktop bottom status bar, clearly separated from top Scope diagnostic bubbles, and formalize stage-checkpoint restart recovery and reconciliation.

## Scope

### Product & architecture documentation
- Clarify the boundary between top Scope diagnostic bubbles (deterministic project/system health states) and the bottom status bar Agent activity feed (AI Agent milestones, outputs, and actionable requests).
- Specify the 5-part structured broadcast model (`Project`, `Object` `#`/`&`/`!`/scope, `AgentRole`, deterministic summary, and `Attention` state), ticker pacing (~3s minimum dwell, hover-to-pause), persistent `ActionRequired` count badge, expandable flyout filters and bulk actions, click-to-jump navigation with Back/Forward history and Chat auto-open, tray alignment, and bounded installation-local persistence with authoritative reconciliation.
- Specify stage/slice-level checkpoint resumption across graceful restarts and unclean crashes.

### Application, Infrastructure & Desktop implementation
- `DevAgents.Application.Contracts`: `AgentActivityRole`, `AgentActivityEventKind`, `AgentActivityAttention`, `AgentActivityTarget`, `AgentActivityMessage`, `AgentActivityState`, `AgentActivityStateChangedEventArgs`, `IAgentActivityService`, and `ITaskService.ReconcileAfterRestartAsync`.
- `DevAgents.Application`: `IAgentActivityStore`, `AgentActivityService` (bounded 300-entry log preserving active `ActionRequired` items, `ReplacementKey` superseding, authoritative reconciliation), and deterministic broadcast/reconciliation wiring in `ManagedIssueService`, `TaskPreparationService`, `SampleTaskService`, and `ChatService`.
- `DevAgents.Infrastructure`: `AgentActivityStoreOptions`, `AgentActivityJsonContext` (source-generated Native AOT JSON), and `AgentActivityStore` using `AtomicJsonFile.Write`.
- `DevAgents.Desktop`: Status bar middle-left `AgentActivityButton` with ticker, persistent action badge, `TopEdgeAlignedLeft` flyout with filters/search/bulk actions, click-to-jump navigation with Back/Forward history, tray synchronization, and all 10 localization files.

## Verification

- Unit and integration tests in `tests/DevAgents.Tests/` covering store serialization, service replacement/reconciliation, and headless Avalonia UI behavior.
- Formatting checks (`dotnet format whitespace`, `dotnet format style`) and full `./build/verify.ps1` verification.
