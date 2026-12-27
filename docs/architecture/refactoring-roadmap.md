# Whole-Project Architecture Audit & Refactoring Roadmap

- Date: 2026-12-26
- Context: Post-merge architectural audit across `src/` (`DevAgents.Application.Contracts`, `DevAgents.Agents`, `DevAgents.Application`, `DevAgents.Infrastructure`, `DevAgents.Desktop`, `DevAgents`) after Issue #74, #75, #77, and #78.

## 1. Completed Architectural Boundaries (Issue #74)

1. **Unified AI Execution Gateway (`IAgentExecutionGateway` / `AgentWorkflow`)**:
   - All AI calls across `ChatService`, `ManagedIssueService`, `IssueWorkflow`, `TaskPreparationService`, and `TaskWorkflowExecutionCoordinator` depend on `IAgentExecutionGateway` rather than concrete `AgentWorkflow` (enforced by `ArchitectureTests.ApplicationServicesDependOnAgentGatewayInsteadOfConcreteAgentWorkflowAsync`).
   - All `IAgentRuntime` references in `Application` stay strictly inside `Agents/AgentWorkflow.cs` and `Runtimes/RuntimeService.cs` (enforced by `ArchitectureTests.ApplicationAiCommunicationIsCentralizedInAgentWorkflowAndRuntimeServiceAsync`).
   - Three isolated priority pools (`Interactive`, `UserAction`, `Background`), default non-interactive stall timeouts, and multi-candidate / credits fallback are governed in one place.
2. **Non-Blocking `RuntimeService` Lock Splitting & TTL**:
   - Separated fast in-memory `_stateLock` from per-profile `_profileInspectGates` and added a 30-second per-profile dispatch-freshness TTL so AI runs never block UI settings/usage refreshes.
3. **Dual-Channel Workflow Events & UI Coalescing**:
   - `TaskWorkflowChangeKind.StateChanged` (150ms coalesced reload) vs. `TaskWorkflowChangeKind.LiveProgress` (300ms throttled in-memory status text, zero disk reads).
4. **Cohesive `TaskWorkflow` Execution Decomposition (`ITaskWorkflowExecutor`)**:
   - Split the 2,243-line `TaskWorkflowExecutionCoordinator` into focused collaborators: `TaskWorkflowExecutionCoordinator` (scheduling & loop orchestration), `TaskWorkflowStateStore` (durable attempt/revision state & orphan recovery), `TaskWorkflowSliceExecutor` (CodeTdd/Documentation/Investigation slice execution), and `TaskWorkflowDeliveryExecutor` (Draft PR & delivery completion).

## 2. Completed Local-First & Performance Boundaries (Issue #82)

1. **Local-First Task Loading, Control & Non-Blocking UI (`ADR-004`)**:
   - Added `ITaskService.ReadLocalAsync` / `ReadLocalInWorkspaceAsync` (zero remote HTTP calls) and updated Desktop Task loading (`LoadTaskDataAsync`, `PreloadEntryTasksAsync`) to use local-first reads.
   - Removed `IssueSyncState.Fresh`, `Issues.State == Pending`, `IsStartupPreview`, and unrelated `IsBusy` UI gates on local Task operations, Manual Task creation, and Scope Settings.
   - Enabled cross-workspace local manual Task creation, editing, and `Start` without instantiating `CreateCatalogWorkspace()`.
2. **`WorkspaceService._gate` Lock Splitting & Local-First Chat**:
   - Released `_gate` before HTTP, Git CLI, and cross-process file claims across `CaptureTaskReadSnapshotAsync`, `CaptureTaskContextsAsync`, `CaptureManualTaskContextAsync`, `WithChatProjectAsync`, `WithTaskAuthorityAsync`, and `CheckChatTextAsync`, preserving TOCTOU revision fencing.
   - Added `WithLocalChatProjectAsync` for offline-capable `ChatIntent.Discuss` (retaining credential-leak checks).
3. **Persistence, Diffing & Incremental Catalog Refresh**:
   - `FileTaskRepository`: added per-file stat caches (`_indexCache`, `_taskCache`, `_preparationCache`), bounded parallel sharded reads, and `ReferenceEquals` O(1) incremental write skipping while preserving disk tamper detection.
   - `WorkspaceBrowserViewModel`: added O(1) `AreTaskOverviewsEquivalent` fast path in `RetainEquivalentRows`, incremental single-project `RefreshCatalogProjectTasksAsync`, and `BackgroundOperationScope` for lifetime-bound background operations.

## 3. Prioritized Follow-Up Refactoring Issues

The remaining structural hotspots should be tackled in dedicated follow-up Issues:

| Priority | Hotspot | Current Metrics | Recommended Refactoring |
| --- | --- | --- | --- |
| **P1** | Desktop Shell God ViewModels (`WorkspaceBrowserViewModel`, `WorkspaceViewModel`) | `WorkspaceBrowserViewModel` (16 partials, ~11,000 LOC), `WorkspaceViewModel` (9 partials, ~5,057 LOC) | Extract standalone child ViewModels per tab/surface (`TaskListViewModel`, `TaskDetailViewModel`, `ProjectSetupViewModel`, `ScopeSettingsViewModel`, `ChatPaneViewModel`) with explicit parent-child messaging instead of 16-file partial classes. |
| **P2** | `WorkspaceService` & `TaskPreparationService` | `WorkspaceService` (4 partials, ~4,500 LOC), `TaskPreparationService` (4 partials, ~3,600 LOC) | Split `WorkspaceService` into `WorkspaceCatalogService`, `WorkspaceScopeSettingsService`, and `WorkspaceSetupService`; split `TaskPreparationService` into `TaskPreparationQueueService`, `TaskValidationService`, and `TaskCrudService`. |
| **P3** | `Application.Contracts` Organization | 167+ flat files in `Dtos/`, 2 `*EventArgs.cs` placed in `Services/` | Group `Dtos/` into domain subfolders (`Chat/`, `Tasks/`, `Runtimes/`, `Workspaces/`, `Activity/`) without changing namespaces; move `AgentActivityStateChangedEventArgs.cs` and `DesktopPreferenceChangedEventArgs.cs` to `Dtos/`. |
| **P4** | Remaining Unbound Fire-and-Forget Tasks | Remaining `_ = ...Async(...)` calls outside Task/Catalog hot paths | Expand `BackgroundOperationScope` adoption across remaining Desktop ViewModels and `WorkspaceService`. |